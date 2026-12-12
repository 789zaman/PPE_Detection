"""Regression tests for the VAPT fixes in the AI worker."""
from __future__ import annotations

import asyncio

from ppe_worker.config import Settings
from ppe_worker.nats.publisher import EventPublisher
from ppe_worker.worker import with_rtsp_credentials

BASE = "rtsp://mediamtx:8554"


def test_reader_credential_added_for_own_mediamtx():
    url = with_rtsp_credentials(f"{BASE}/cam-live-01", BASE, "reader", "p@ss/word")
    assert url == "rtsp://reader:p%40ss%2Fword@mediamtx:8554/cam-live-01"


def test_foreign_or_already_authenticated_urls_untouched():
    assert with_rtsp_credentials("rtsp://10.0.0.8/stream", BASE, "u", "p") == "rtsp://10.0.0.8/stream"
    assert with_rtsp_credentials(f"rtsp://x:y@mediamtx:8554/a", BASE, "u", "p") == "rtsp://x:y@mediamtx:8554/a"
    assert with_rtsp_credentials(f"{BASE}/a", BASE, "", "") == f"{BASE}/a"


def test_no_default_internal_token():
    assert Settings(_env_file=None).internal_token == ""


def test_backend_internal_base_derived_from_config_url():
    s = Settings(_env_file=None, backend_config_url="http://backend:8081/internal/ai/configuration")
    assert s.backend_internal_base == "http://backend:8081/internal/ai"


def test_violation_falls_back_to_http_when_nats_unavailable():
    s = Settings(_env_file=None, internal_token="t" * 40, nats_enabled=False,
                 backend_config_url="http://backend:8081/internal/ai/configuration")
    publisher = EventPublisher(s)
    posted: list[tuple[str, bytes]] = []
    publisher._post = lambda url, body: posted.append((url, body))
    asyncio.run(publisher.publish("ppe.v1.violation.created", {"eventId": "1"}))
    asyncio.run(publisher.publish("ppe.v1.camera.status", {"eventId": "2"}))
    assert [u for u, _ in posted] == ["http://backend:8081/internal/ai/events/violation"]


def test_no_http_fallback_without_token():
    s = Settings(_env_file=None, internal_token="", nats_enabled=False)
    publisher = EventPublisher(s)
    posted: list = []
    publisher._post = lambda url, body: posted.append(url)
    asyncio.run(publisher.publish("ppe.v1.violation.created", {"eventId": "1"}))
    assert posted == []


class _FakeNc:
    def __init__(self):
        self.core: list[str] = []

    async def publish(self, subject, body):
        self.core.append(subject)


class _FakeJs:
    def __init__(self):
        self.durable: list[str] = []

    async def publish(self, subject, body):
        self.durable.append(subject)


def test_heartbeats_use_core_nats_and_violations_use_jetstream():
    publisher = EventPublisher(Settings(_env_file=None))
    publisher._nc, publisher._js = _FakeNc(), _FakeJs()
    for subject in ("ppe.v1.worker.status", "ppe.v1.camera.status", "ppe.v1.violation.created"):
        asyncio.run(publisher.publish(subject, {"eventId": subject}))
    assert publisher._nc.core == ["ppe.v1.worker.status", "ppe.v1.camera.status"]
    assert publisher._js.durable == ["ppe.v1.violation.created"]
