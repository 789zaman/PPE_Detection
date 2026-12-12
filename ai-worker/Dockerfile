FROM python:3.12-slim
WORKDIR /app
# No libgl1/libglib: the worker uses opencv-python-headless, and libgl1 dragged in
# Mesa/LLVM/libxml2 (the image's only Critical CVE). If requirements-ml.txt
# (ultralytics -> non-headless opencv) is ever installed here, add libgl1 back.
RUN apt-get update && apt-get upgrade -y && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/* \
    && useradd --no-create-home --uid 10001 ppe \
    && mkdir -p /data/media/snapshots && chown -R 10001:10001 /data
COPY requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt
COPY src/ src/
COPY models/ models/
ENV PYTHONPATH=/app/src
ENV MODELS_DIR=/app/models
ENV MEDIA_ROOT=/data/media
EXPOSE 8081
USER 10001
HEALTHCHECK --interval=15s --timeout=5s --retries=8 CMD curl -fsS http://127.0.0.1:8081/health/live || exit 1
CMD ["python", "-m", "ppe_worker.main"]
