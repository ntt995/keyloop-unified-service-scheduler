#!/usr/bin/env bash
# Runs the Postman collection against a running stack with Newman (ADR 0010). It is an optional
# smoke test, not part of verify.sh. It doesn't start or remove containers. It books fixed dates
# within the 6-month booking limit, so it needs a fresh database each run (tests/api/README.md):
#
#   docker compose down -v && docker compose up -d --build
#   ./scripts/api-smoke.sh                              API on http://localhost:8080
#   BASE_URL=http://localhost:9090 ./scripts/api-smoke.sh
#   API_WAIT_SECONDS=120 ./scripts/api-smoke.sh         wait longer for the API (default 60)
#
# Extra arguments go to Newman, for example: ./scripts/api-smoke.sh --folder "00 Setup" --verbose
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/.."

# Pinned by ADR 0010. Upgrades go through review.
NEWMAN="newman@6.2.3"
BASE_URL="${BASE_URL:-http://localhost:8080}"
API_WAIT_SECONDS="${API_WAIT_SECONDS:-60}"
BASE_URL="${BASE_URL%/}"

if [[ ! "$API_WAIT_SECONDS" =~ ^[0-9]+$ ]]; then
  echo "FAIL: API_WAIT_SECONDS must be a whole number of seconds, not '$API_WAIT_SECONDS'" >&2
  exit 1
fi

for tool in curl npx; do
  if ! command -v "$tool" >/dev/null 2>&1; then
    echo "FAIL: '$tool' is not installed" >&2
    exit 1
  fi
done

# The API gives this problem code for an unknown appointment only after asking its database.
probe="$BASE_URL/appointments/00000000-0000-0000-0000-000000000000"
echo "waiting for the API at $BASE_URL (up to ${API_WAIT_SECONDS}s)"
deadline=$((SECONDS + API_WAIT_SECONDS))
until [[ "$(curl -s --max-time 5 "$probe" || true)" == *APPOINTMENT_NOT_FOUND* ]]; do
  if ((SECONDS >= deadline)); then
    echo "FAIL: no working API at $BASE_URL. Start it with: docker compose up -d --build" >&2
    echo "      If it still fails: docker compose ps -a, then docker compose logs api" >&2
    exit 1
  fi
  sleep 1
done

exec npx --yes "$NEWMAN" run tests/api/postman/scheduler.postman_collection.json \
  --environment tests/api/postman/local.postman_environment.json \
  --env-var "baseUrl=$BASE_URL" \
  --timeout-request 30000 \
  "$@"
