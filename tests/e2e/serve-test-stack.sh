#!/bin/sh
set -eu

repo=$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd)
project="dental-pms-e2e-$$"
export PMS_PORT="${PMS_E2E_PORT:-18080}"
export PMS_DEMO_PASSWORD="${PMS_DEMO_PASSWORD:-DentalDemo!2026}"
# Scenarios start from the small seed; the demo-only showcase data would add unrelated cases.
export PMS_SHOWCASE=false
export PMS_AUTOSTART=false
export PMS_AUTOREPLAN=false
export PMS_SIMULATOR=false
export PMS_AGENT=template
export PMS_ANTHROPIC_API_KEY=

compose() {
  docker compose --project-directory "$repo" -f "$repo/compose.yaml" -p "$project" "$@"
}

trap 'compose down --volumes' EXIT
trap 'exit 0' INT TERM

if ! compose up --build -d; then
  compose logs
  exit 1
fi

while :; do
  sleep 1 &
  wait "$!"
done
