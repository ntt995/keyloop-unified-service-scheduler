#!/usr/bin/env bash
# Checks that a .NET service whose startup fails ends its container. As process 1 in a container, a
# .NET process with an unhandled exception stays running and uses a full CPU core, so
# docker-compose.yml gives both services Docker's init process (`init: true`).
#
#   ./scripts/check-startup-exit.sh        needs Docker and .env; builds the two images first
#
# It uses one-off containers, which it removes. It doesn't touch a running stack. It isn't part of
# verify.sh.
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/.."

EXIT_WAIT_SECONDS=30
# No host has this name, so the connection fails at once. No password is needed to get that far.
UNREACHABLE="Host=no-such-db;Database=scheduler;Username=nobody"
API_PROBE="startup-exit-check-api-$$"
MIGRATOR_PROBE="startup-exit-check-migrator-$$"

cleanup() {
  docker rm -f "$API_PROBE" "$MIGRATOR_PROBE" >/dev/null 2>&1 || true
}
trap cleanup EXIT

failures=0
fail() {
  echo "FAIL: $1" >&2
  failures=$((failures + 1))
}

inspect() {
  docker inspect -f "$2" "$1"
}

wait_for_exit() {
  local deadline=$((SECONDS + EXIT_WAIT_SECONDS))
  while [[ "$(inspect "$1" '{{.State.Running}}')" == "true" ]] && ((SECONDS < deadline)); do
    sleep 1
  done
}

docker compose build --quiet api migrator

# The API's startup check can't reach the database, so the host fails to start.
docker compose run -d --no-deps --name "$API_PROBE" \
  -e "Persistence__ConnectionString=$UNREACHABLE" api >/dev/null
wait_for_exit "$API_PROBE"

# Captured first: in a pipe, grep -q stops reading early, and pipefail then reports docker's SIGPIPE.
api_log="$(docker logs "$API_PROBE" 2>&1)"

if [[ "$api_log" != *"Unhandled exception"* ]]; then
  fail "api: the probe didn't fail at startup, so this run proves nothing"
elif [[ "$(inspect "$API_PROBE" '{{.State.Running}}')" == "true" ]]; then
  fail "api: still running ${EXIT_WAIT_SECONDS}s after its startup failed"
elif [[ "$(inspect "$API_PROBE" '{{.State.ExitCode}}')" == "0" ]]; then
  fail "api: exited with code 0 although its startup failed"
else
  echo "ok: api exited with code $(inspect "$API_PROBE" '{{.State.ExitCode}}') after its startup failed"
fi

# The migrator handles the failures we can cause from outside, so a crash can't be provoked. Check
# that its container gets the init process.
docker compose run -d --no-deps --name "$MIGRATOR_PROBE" \
  -e "SCHEDULER_OWNER_CONNECTION=$UNREACHABLE" migrator >/dev/null
wait_for_exit "$MIGRATOR_PROBE"

if [[ "$(inspect "$MIGRATOR_PROBE" '{{.HostConfig.Init}}')" != "true" ]]; then
  fail "migrator: its container has no init process"
elif [[ "$(inspect "$MIGRATOR_PROBE" '{{.State.Running}}')" == "true" ]]; then
  fail "migrator: still running ${EXIT_WAIT_SECONDS}s after it couldn't reach the database"
elif [[ "$(inspect "$MIGRATOR_PROBE" '{{.State.ExitCode}}')" != "1" ]]; then
  fail "migrator: expected exit code 1, got $(inspect "$MIGRATOR_PROBE" '{{.State.ExitCode}}')"
else
  echo "ok: migrator has an init process and exited with code 1"
fi

if ((failures > 0)); then
  echo "STARTUP EXIT CHECK FAILED ($failures)" >&2
  exit 1
fi
echo "STARTUP EXIT CHECK PASSED"
