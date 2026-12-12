#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
[[ -f .env ]] || scripts/gen-secrets.sh
docker compose up -d --build
docker compose ps
