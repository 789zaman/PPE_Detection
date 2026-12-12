#!/usr/bin/env bash
# Create .env from .env.example (if missing) and fill every empty or known-compromised
# secret with a fresh random value. Existing strong secrets are kept. A backup of the
# previous .env is written next to it.
set -euo pipefail
cd "$(dirname "$0")/.."

SECRETS=(POSTGRES_PASSWORD REDIS_PASSWORD NATS_TOKEN JWT_KEY INTERNAL_TOKEN
         MEDIAMTX_API_PASSWORD MEDIAMTX_PUBLISH_PASSWORD MEDIAMTX_READ_PASSWORD)
# Values that were committed to the repository before the VAPT fixes.
COMPROMISED='^(dev-only-change-me-please-use-32-chars!|dev-internal-token|ppe_dev_password)$'

if [[ -f .env ]]; then
  cp .env ".env.bak.$(date +%Y%m%d%H%M%S)"
else
  cp .env.example .env
fi
chmod 600 .env
# Normalise Windows line endings so values compare correctly.
sed -i.tmp 's/\r$//' .env && rm -f .env.tmp

# Add any settings the existing .env does not have yet.
while IFS= read -r line; do
  [[ "$line" =~ ^([A-Z_]+)= ]] || continue
  grep -q "^${BASH_REMATCH[1]}=" .env || echo "$line" >> .env
done < .env.example

rotated_pg=0
for key in "${SECRETS[@]}"; do
  current="$(grep -E "^${key}=" .env | tail -1 | cut -d= -f2- || true)"
  if [[ -z "$current" || ${#current} -lt 32 || "$current" =~ $COMPROMISED ]]; then
    value="$(openssl rand -hex 32)"
    sed -i.tmp "s|^${key}=.*|${key}=${value}|" .env && rm -f .env.tmp
    echo "generated ${key}"
    [[ "$key" == POSTGRES_PASSWORD && -n "$current" ]] && rotated_pg=1
  fi
done

# The committed defaults must not survive in an existing .env either.
sed -i.tmp 's|^ASPNETCORE_ENVIRONMENT=Development$|ASPNETCORE_ENVIRONMENT=Production|' .env && rm -f .env.tmp

if [[ $rotated_pg == 1 ]]; then
  cat <<'MSG'

POSTGRES_PASSWORD changed. An existing postgres_data volume still has the old password:
  docker compose exec postgres psql -U ppe -d ppe -c "ALTER USER ppe PASSWORD '<new value from .env>';"
(or remove the volume on a throwaway environment).
MSG
fi
echo ".env ready."
