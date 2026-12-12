from __future__ import annotations

from pydantic_settings import BaseSettings, SettingsConfigDict


class Settings(BaseSettings):
    model_config = SettingsConfigDict(env_file=".env", extra="ignore")

    ai_mode: str = "mock"
    model_name: str = "yolov11s"
    model_path: str = ""
    models_dir: str = "models"
    nats_url: str = "nats://127.0.0.1:4222"
    nats_enabled: bool = True
    health_port: int = 8081
    backend_config_url: str = "http://127.0.0.1:5288/internal/ai/configuration"
    # VAPT F-4: no default; must come from the environment (INTERNAL_TOKEN).
    internal_token: str = ""
    # VAPT F-2: NATS requires a token (NATS_TOKEN).
    nats_token: str = ""
    # VAPT O-9: post violations to the backend over HTTP when NATS is unavailable.
    http_fallback_enabled: bool = True
    # VAPT F-1: MediaMTX reader credential for RTSP pulls (MEDIAMTX_READ_USER/PASSWORD).
    mediamtx_read_user: str = ""
    mediamtx_read_password: str = ""
    media_root: str = "data/media"
    worker_id: str = "ai-worker-01"
    imgsz: int = 960
    confidence: float = 0.25
    iou: float = 0.45
    device: str = "cpu"
    temporal_min_consecutive: int = 3
    temporal_clear_consecutive: int = 5
    temporal_window_ms: int = 1500
    association_threshold: float = 0.15
    frame_interval_seconds: float = 0.5
    mediamtx_rtsp_base: str = "rtsp://127.0.0.1:8554"
    config_refresh_seconds: int = 30


    @property
    def backend_internal_base(self) -> str:
        url = self.backend_config_url.rstrip("/")
        suffix = "/configuration"
        return url[: -len(suffix)] if url.endswith(suffix) else url


def get_settings() -> Settings:
    return Settings()
