from __future__ import annotations

import asyncio
import json
import logging
import urllib.request

from ppe_worker.config import Settings

log = logging.getLogger("ppe.nats")

# Only violations are durable (JetStream). Heartbeats are plain NATS messages so they
# never queue up in front of live alerts; the backend owns the stream definition.
DURABLE_SUBJECTS = ("ppe.v1.violation.>", "ppe.v1.configuration.>")
STATUS_SUBJECTS = frozenset({"ppe.v1.worker.status", "ppe.v1.camera.status"})


class EventPublisher:
    def __init__(self, settings: Settings) -> None:
        self.settings = settings
        self.connected = False
        self._nc = None
        self._js = None
        self.published: list[tuple[str, dict]] = []

    async def connect(self) -> None:
        if not self.settings.nats_enabled:
            self.connected = False
            return
        import nats

        options = {
            "reconnect_time_wait": 2,
            "max_reconnect_attempts": -1,
            "name": self.settings.worker_id,
        }
        if self.settings.nats_token:
            options["token"] = self.settings.nats_token
        self._nc = await nats.connect(self.settings.nats_url, **options)
        self._js = self._nc.jetstream()
        try:
            await self._js.add_stream(name="PPE", subjects=list(DURABLE_SUBJECTS))
        except Exception:
            log.info("nats_stream_exists")
        self.connected = True
        log.info("nats_connected", extra={"workerId": self.settings.worker_id})

    async def publish(self, subject: str, payload: dict) -> None:
        body = json.dumps(payload).encode("utf-8")
        self.published.append((subject, payload))
        if subject in STATUS_SUBJECTS:
            if self._nc is not None:
                try:
                    await self._nc.publish(subject, body)
                    return
                except Exception:
                    log.warning("nats_status_publish_failed", extra={"subject": subject})
            await self._http_fallback(subject, body)
            return
        if self._js is not None:
            try:
                await self._js.publish(subject, body)
                return
            except Exception:
                log.warning("nats_publish_failed_trying_http", extra={"subject": subject})
        await self._http_fallback(subject, body)

    # Violations must not be lost when NATS is down (VAPT O-9): fall back to the
    # backend's internal HTTP endpoints, authenticated with the internal token.
    _HTTP_ROUTES = {
        "ppe.v1.violation.created": "/events/violation",
        "ppe.v1.violation.resolved": "/events/violation",
        "ppe.v1.worker.status": "/workers/heartbeat",
    }

    async def _http_fallback(self, subject: str, body: bytes) -> None:
        route = self._HTTP_ROUTES.get(subject)
        if route is None or not self.settings.http_fallback_enabled or not self.settings.internal_token:
            return
        url = self.settings.backend_internal_base + route
        try:
            await asyncio.to_thread(self._post, url, body)
        except Exception:
            log.warning("http_fallback_failed", extra={"subject": subject})

    def _post(self, url: str, body: bytes) -> None:
        request = urllib.request.Request(
            url,
            data=body,
            method="POST",
            headers={
                "Content-Type": "application/json",
                "X-Internal-Token": self.settings.internal_token,
            },
        )
        with urllib.request.urlopen(request, timeout=5) as response:
            response.read()

    async def subscribe_config(self, callback) -> None:
        if self._nc is None:
            return

        async def handler(msg):
            await callback()

        await self._nc.subscribe("ppe.v1.configuration.changed", cb=handler)

    async def close(self) -> None:
        if self._nc is not None:
            await self._nc.drain()
            self.connected = False
