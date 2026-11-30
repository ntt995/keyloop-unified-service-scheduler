#!/usr/bin/env bash
# Checks that a .NET service whose startup fails ends its container. As process 1 in a container, a
# .NET process with an unhandled exception stays running and uses a full CPU core, so
# docker-compose.yml gives both services Docker's init process (`init: true`).
#
#   ./scripts/check-startup-exit.sh        needs Docker and .env; builds the two images first
#
# It leaves a running stack's containers alone and removes its own one-off containers. It does
# rebuild and retag the two images, so a later `docker compose up` uses the current source. With no
# stack running, Compose may also create the project's network and database volume, which stay.
# It isn't part of verify.sh.
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/.."

EXIT_WAIT_SECONDS=30
# No host has this name, so the API's connection fails at once. No password is needed to get that far.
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

# Each docker call below is a plain assignment. Inside [[ ]], `set -e` ignores a failing command, and
# an empty answer could then read as "not running, exit code not 0".
wait_for_exit() {
  local deadline=$((SECONDS + EXIT_WAIT_SECONDS)) running
  running="$(docker inspect -f '{{.State.Running}}' "$1")"
  while [[ "$running" == "true" ]] && ((SECONDS < deadline)); do
    sleep 1
    running="$(docker inspect -f '{{.State.Running}}' "$1")"
  done
}

# check_failed_start <service> <container name> [compose run options...]
# Starts a one-off container whose startup crashes, and requires the crash to end it.
check_failed_start() {
  local service="$1" name="$2" log state status code init
  shift 2
  docker compose run -d --no-deps --name "$name" "$@" "$service" >/dev/null
  wait_for_exit "$name"
  # Captured first: in a pipe, grep -q stops reading early, and pipefail then reports docker's SIGPIPE.
  log="$(docker logs "$name" 2>&1)"
  state="$(docker inspect -f '{{.State.Status}} {{.State.ExitCode}} {{.HostConfig.Init}}' "$name")"
  read -r status code init <<<"$state"
  docker rm -f "$name" >/dev/null

  if [[ "$log" != *"Unhandled exception"* ]]; then
    fail "$service: the probe didn't crash at startup, so this run proves nothing"
  elif [[ "$status" != "exited" ]]; then
    fail "$service: still $status ${EXIT_WAIT_SECONDS}s after it started with a startup crash"
  elif [[ ! "$code" =~ ^[1-9][0-9]*$ ]]; then
    fail "$service: expected a non-zero exit code after a startup crash, got '$code'"
  elif [[ "$init" != "true" ]]; then
    # Checked as well as the behaviour: on another platform the crash might end the container anyway.
    fail "$service: its container has no init process"
  else
    echo "ok: $service exited with code $code after a startup crash"
  fi
}

docker compose build --quiet api migrator

# The API's startup check can't reach the database, so the host fails to start.
check_failed_start api "$API_PROBE" -e "Persistence__ConnectionString=$UNREACHABLE"

# The migrator handles connection errors itself. To make it crash, hide a library that it loads
# before its own error handling starts.
check_failed_start migrator "$MIGRATOR_PROBE" -v /dev/null:/app/dbup-core.dll:ro

if ((failures > 0)); then
  echo "STARTUP EXIT CHECK FAILED ($failures)" >&2
  exit 1
fi
echo "STARTUP EXIT CHECK PASSED"
