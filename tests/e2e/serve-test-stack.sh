#!/bin/sh
set -eu

repo=$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd)
project="dental-pms-e2e-$$"
export PMS_PORT="${PMS_E2E_PORT:-18080}"
export PMS_DEMO_PASSWORD="${PMS_DEMO_PASSWORD:-DentalDemo!2026}"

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
