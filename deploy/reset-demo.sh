#!/usr/bin/env bash
# Puts the live demo back to fresh data: drops the database and seeds it again with dates relative to today.
# Sign-in keys and HTTPS certificates are kept. Run from cron nightly (see docs/DEPLOY.md), or by hand.
set -euo pipefail
cd "$(dirname "$0")/.."
compose=(docker compose -f compose.yaml -f deploy/compose.prod.yaml --env-file deploy/.env)
"${compose[@]}" stop app migrate database
"${compose[@]}" rm -f app migrate database
docker volume rm "${COMPOSE_PROJECT_NAME:-dental-pms}_database_data"
"${compose[@]}" up -d
for _ in $(seq 1 120); do
  if "${compose[@]}" exec -T caddy wget -qO- http://app:8080/health/ready >/dev/null 2>&1; then
    echo "$(date -u +%FT%TZ) demo reset, ready"
    exit 0
  fi
  sleep 5
done
echo "$(date -u +%FT%TZ) demo reset, but the app is not ready after 10 minutes" >&2
exit 1
