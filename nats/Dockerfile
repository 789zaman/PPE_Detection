# VAPT N-4: run NATS as an unprivileged user. The JetStream volume is created from
# /data, so it inherits this ownership on first start.
FROM nats:2.15-alpine
RUN apk upgrade --no-cache && addgroup -S -g 10002 nats && adduser -S -D -H -u 10002 -G nats nats \
    && mkdir -p /data && chown nats:nats /data
USER 10002:10002
