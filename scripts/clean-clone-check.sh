#!/usr/bin/env bash
# Checks that a fresh clone runs as the README says (T9-05: V-11, NFR-8, ADR 0006). It clones the
# committed HEAD into a temporary folder, fills .env from .env.example with throwaway passwords,
# runs `docker compose up -d --build`, waits for the API and sends the README's example booking,
# which must get 201. Then it removes everything it created: containers, volume, network and images.
#
#   ./scripts/clean-clone-check.sh                            the API on host port 8080, as in the README
#   CLEAN_CLONE_API_PORT=18080 ./scripts/clean-clone-check.sh when 8080 is taken, e.g. by your own stack
#   CLEAN_CLONE_WAIT_SECONDS=300 ./scripts/clean-clone-check.sh  wait longer for the API (default 120)
#
# It checks what is committed, not your working tree. It needs git, Docker with Compose, and curl.
# Another port needs Compose 2.24.4 or later (`!override`). It isn't part of verify.sh.
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/.."

API_PORT="${CLEAN_CLONE_API_PORT:-8080}"
WAIT_SECONDS="${CLEAN_CLONE_WAIT_SECONDS:-120}"
PROJECT="clean-clone-check-$$"

# The README's example booking: C1's vehicle V1, an Oil Change at D1, 09:00 UTC next Monday, which is
# inside the 6-month booking limit and D1's hours. Its date is worked out as the README does it
# (BSD date on macOS, then GNU date). The seed data's IDs are fixed (data-model §8).
DAY="$(date -u -v+1d -v+mon +%F 2>/dev/null || date -u -d 'next monday' +%F)"
EXAMPLE_BOOKING="{
  \"customerId\": \"00000000-0000-7000-8000-000000000c01\",
  \"vehicleId\": \"00000000-0000-7000-8000-000000000e01\",
  \"serviceTypeId\": \"00000000-0000-7000-8000-0000000005e1\",
  \"dealershipId\": \"00000000-0000-7000-8000-000000000d01\",
  \"startAt\": \"${DAY}T09:00:00Z\"
}"

for value in "$API_PORT" "$WAIT_SECONDS"; do
  if [[ ! "$value" =~ ^[0-9]+$ ]]; then
    echo "FAIL: CLEAN_CLONE_API_PORT and CLEAN_CLONE_WAIT_SECONDS must be whole numbers, not '$value'" >&2
    exit 1
  fi
done
# Base 10, so a leading zero isn't read as octal.
API_PORT=$((10#$API_PORT))
WAIT_SECONDS=$((10#$WAIT_SECONDS))
BASE_URL="http://localhost:$API_PORT"
if ((API_PORT < 1 || API_PORT > 65535)); then
  echo "FAIL: CLEAN_CLONE_API_PORT must be between 1 and 65535, not $API_PORT" >&2
  exit 1
fi

for tool in git docker curl; do
  if ! command -v "$tool" >/dev/null 2>&1; then
    echo "FAIL: '$tool' is not installed" >&2
    exit 1
  fi
done

# Something already answering on the port would make the checks below talk to the wrong API.
if curl -s --max-time 2 -o /dev/null "$BASE_URL/"; then
  echo "FAIL: something already listens on port $API_PORT. Stop it, or set CLEAN_CLONE_API_PORT" >&2
  exit 1
fi

if [[ -n "$(git status --porcelain)" ]]; then
  echo "note: your working tree has changes; this checks the committed HEAD only"
fi

work="$(mktemp -d)"
clone="$work/repo"
started=0

cleanup() {
  local status=$?
  if ((started)); then
    echo "removing the stack (containers, volume, network, images)"
    (cd "$clone" && docker compose -p "$PROJECT" down -v --rmi local --remove-orphans >/dev/null 2>&1) ||
      echo "WARNING: 'docker compose -p $PROJECT down' failed; remove what is left by hand" >&2
  fi
  rm -rf "$work"
  exit "$status"
}
trap cleanup EXIT

# 32 hex characters: letters and digits only, as .env.example asks.
password() {
  od -An -tx1 -N16 /dev/urandom | tr -d ' \n'
}

git clone --quiet "$PWD" "$clone"
echo "cloned $(git -C "$clone" rev-parse --short HEAD) into a temporary folder"
cd "$clone"

# README: cp .env.example .env, then replace every change-me value.
while IFS= read -r line || [[ -n "$line" ]]; do
  if [[ "$line" == *=change-me ]]; then
    echo "${line%change-me}$(password)"
  else
    echo "$line"
  fi
done <.env.example >.env
if grep -qE '^[^#]*=change-me' .env; then
  echo "FAIL: .env.example has a change-me value this script couldn't replace" >&2
  exit 1
fi

if [[ "$API_PORT" != "8080" ]]; then
  # Compose reads this file next to docker-compose.yml by itself. !override replaces the port list
  # instead of adding to it.
  printf 'services:\n  api:\n    ports: !override\n      - "%s:8080"\n' "$API_PORT" >docker-compose.override.yml
  echo "API on host port $API_PORT (docker-compose.override.yml in the clone only)"
fi

started=1
docker compose -p "$PROJECT" up -d --build

echo "waiting for the API at $BASE_URL (up to ${WAIT_SECONDS}s)"
deadline=$((SECONDS + WAIT_SECONDS))
until [[ "$(curl -s -o /dev/null -w '%{http_code}' --max-time 5 "$BASE_URL/openapi/v1.json" || true)" == "200" ]]; do
  if ((SECONDS >= deadline)); then
    echo "FAIL: the API didn't answer within ${WAIT_SECONDS}s" >&2
    docker compose -p "$PROJECT" ps -a >&2
    docker compose -p "$PROJECT" logs --no-color --tail 50 >&2
    exit 1
  fi
  sleep 2
done

response="$work/booking.json"
status="$(curl -s -o "$response" -w '%{http_code}' --max-time 30 \
  -X POST "$BASE_URL/appointments" \
  -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $(uuidgen 2>/dev/null || cat /proc/sys/kernel/random/uuid)" \
  --data "$EXAMPLE_BOOKING" || true)"
echo "booking: $status"
cat "$response"
echo

if [[ "$status" != "201" ]]; then
  echo "FAIL: expected 201 for the README example booking" >&2
  exit 1
fi
echo "CLEAN CLONE CHECK PASSED"
