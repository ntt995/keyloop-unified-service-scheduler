#!/usr/bin/env bash
# The local gate (ADR 0009 decision 8). Runs the steps in order and stops at the first failure.
#
#   ./scripts/verify.sh                             full gate; integration tests need Docker
#   VERIFY_SKIP_INTEGRATION=1 ./scripts/verify.sh   unit tests only; Docker isn't required
#
# "Not required" doesn't mean "not used". When Docker is reachable, a unit-only run still tries to
# start containers: xUnit creates the PostgreSQL fixture even if no selected test needs it, and one
# TestSupport unit test starts an image that can't exist. Unit tests don't fail if that goes wrong.
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/.."

SOLUTION="Keyloop.Scheduler.slnx"
current_step="start"

step() {
  current_step="$1"
  printf '\n==> %s\n' "$current_step"
}

on_exit() {
  local status=$?
  if [[ $status -ne 0 ]]; then
    printf '\nVERIFY FAILED at step: %s (exit %d)\n' "$current_step" "$status" >&2
  fi
}
trap on_exit EXIT

step "1/6 restore"
dotnet restore "$SOLUTION"

step "2/6 format check"
dotnet format "$SOLUTION" --verify-no-changes --no-restore

step "3/6 build (warnings are errors; writes docs/api/openapi.json)"
# No connection string: the build launches the API to write the OpenAPI document, and that launch
# must not need a database (ADR 0008 rule 3).
env -u Persistence__ConnectionString dotnet build "$SOLUTION" --no-restore -c Release

if [[ "${VERIFY_SKIP_INTEGRATION:-0}" == "1" ]]; then
  step "4/6 tests, Category=Unit only (VERIFY_SKIP_INTEGRATION=1)"
  dotnet test --solution "$SOLUTION" --no-build -c Release --filter-trait "Category=Unit"
else
  step "4/6 tests, all categories"
  dotnet test --solution "$SOLUTION" --no-build -c Release
fi

step "5/6 package pins (ADR 0007 rule 7, ADR 0009 decision 10)"
packages="$(dotnet list "$SOLUTION" package --include-transitive --no-restore)"
echo "$packages"

# The listing must contain package rows, otherwise the checks below would pass on nothing.
if ! grep -qE '^ *> ' <<<"$packages"; then
  echo "FAIL: 'dotnet list package' returned no package rows" >&2
  exit 1
fi

# No Microsoft.* package may resolve to 11.x. It would need .NET 11 or pull 11.x packages in.
# The listing repeats a package once per project, so the offenders are de-duplicated.
offenders="$(awk '
  $1 == ">" && $2 ~ /^Microsoft\./ {
    for (i = 3; i <= NF; i++) if ($i ~ /^11\./) print $2 " " $i
  }' <<<"$packages" | sort -u)"
if [[ -n "$offenders" ]]; then
  echo "$offenders" | sed 's/^/FAIL: /' >&2
  echo "FAIL: a Microsoft.* package resolves to 11.x" >&2
  exit 1
fi

# Every package pinned in Directory.Packages.props must resolve to exactly that version.
pins="$(sed -n 's/.*<PackageVersion Include="\([^"]*\)" Version="\([^"]*\)".*/\1 \2/p' Directory.Packages.props)"
if [[ -z "$pins" ]]; then
  echo "FAIL: no <PackageVersion> pins found in Directory.Packages.props" >&2
  exit 1
fi
drift="$(awk '
  NR == FNR { pinned[$1] = $2; next }
  $1 == ">" && ($2 in pinned) && $NF != pinned[$2] {
    print $2 " resolves to " $NF ", pinned " pinned[$2]
  }' <(echo "$pins") <(echo "$packages") | sort -u)"
if [[ -n "$drift" ]]; then
  echo "$drift" | sed 's/^/FAIL: /' >&2
  echo "FAIL: a pinned package resolves to a different version" >&2
  exit 1
fi
echo "pins OK: $(echo "$pins" | wc -l | tr -d ' ') pinned, none drifted, no Microsoft.* 11.x"

step "6/6 openapi check (ADR 0008)"
# Step 3 regenerates the document whenever the API assembly changed (an up-to-date build skips it;
# a fresh checkout, as in CI, always generates). Any difference from git means the contract changed
# and the new document wasn't committed. A hand-edited file with unchanged code is caught by the
# served-equals-committed test in step 4. An untracked file shows no difference, so it must be tracked.
git ls-files --error-unmatch docs/api/openapi.json >/dev/null
git diff --exit-code docs/api/openapi.json || { echo "openapi.json is stale: commit the regenerated file"; exit 1; }
echo "openapi.json is current"

printf '\nALL CHECKS PASSED\n'
