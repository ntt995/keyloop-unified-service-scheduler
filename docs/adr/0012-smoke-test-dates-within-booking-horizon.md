# 0012. Smoke-test dates within the booking horizon, on a fresh database each run

- **Status:** Accepted (2026-12-03)
- **Date:** 2026-12-03
- **Deciders:** human; proposed by AI. The human chose "fixed offsets from today, fresh database per
  run" on 2026-12-03, when the booking horizon was introduced
- **Related:** requirements FR-1, A-12 (6-month booking horizon); [ADR 0010](0010-postman-newman-smoke-tests.md)
  (this ADR supersedes its decision 6 only; decisions 1–5 stand); [`tests/api/README.md`](../../tests/api/README.md)

## Context

ADR 0010 decision 6 says: "the real API uses the real clock, so each run books random weeks far in
the future. Reruns then need no database reset." The collection picked random Mondays between one
year and about 5,800 years ahead, so two runs practically never shared a slot.

Requirements A-12 (2026-12-03) rejects a start more than 6 months after the current time with
`START_TOO_FAR_AHEAD`. Every booking the collection makes must now fall within about 26 weeks. The
collection uses up to 11 distinct weeks per run, and the seed data has only two vehicles at D1, so
two runs on one database can't be kept apart reliably.

ADR 0010 decision 2 still applies: `scripts/api-smoke.sh` neither starts nor removes containers.

## Options considered

### Option A — Fixed offsets from today; a fresh database for each run
`weekNN` is the Monday NN weeks after the coming one (1–11). The docs and the script header say to
run `docker compose down -v` and `up` before each run.
- Pros: deterministic; every run on a fresh database sees the same layout, so a failure is a real
  failure. The simplest change to the scripts.
- Cons: a second run on the same database fails (checked: 49 of 104 assertions failed on a rerun).
  The reset deletes any other local data in the Compose volume.

### Option B — Random weeks inside the horizon
Pick each folder's Mondays at random among the ~25 weeks the limit allows.
- Pros: a rerun usually passes without a reset.
- Cons: with 11 weeks drawn from ~25, a rerun shares a week with the previous run most of the time,
  so failures would be frequent and look random. A flaky smoke test is worse than one with a
  stated precondition.

### Option C — The runner resets the database itself
`api-smoke.sh` runs `docker compose down -v` and `up` before Newman.
- Pros: no manual step.
- Cons: contradicts ADR 0010 decision 2. A script that silently deletes the local volume is
  surprising and destructive.

## Comparison

| Criterion | Option A | Option B | Option C |
|---|---|---|---|
| Deterministic result | Yes | No (frequent collisions on rerun) | Yes |
| Rerun without a reset | No | Usually not | Yes (the script resets) |
| Destructive step is explicit and user-run | Yes | Not needed, but flaky | No |
| Consistent with ADR 0010 decisions 1–5 | Yes | Yes | No (decision 2) |

## Decision

We choose **Option A**, because it keeps the smoke test deterministic and keeps the destructive
reset a visible step the user runs. It replaces ADR 0010 decision 6 with:

6. **Clock:** the real API uses the real clock, so each folder books fixed Mondays 1–11 weeks after
   the coming one, within the booking horizon (A-12). AC-14 books 30 weeks ahead to show the
   rejection. Each run needs a fresh database: `docker compose down -v`, then `up`.

## Consequences

- Positive: results are repeatable. AC-14 is covered beyond the limit; its exact boundary stays in
  the .NET acceptance tests, which control the clock.
- Negative / accepted downsides: reruns need a reset, which deletes the local database. On a Monday
  the README example books the same slot as `week01`, so the README example and the collection
  shouldn't share a database either.
- Cost and difficulty of reversing: low. The date code is seven pre-request scripts.
- Follow-ups after acceptance (done 2026-12-03): ADR 0010's status line names this ADR; the index
  in `docs/adr/README.md` is updated; the decision is logged in `docs/ai-collaboration.md` (Entry 34).

## Verification

- 2026-12-03: `api-smoke.sh` against a new Compose project (fresh volume) → 89 requests,
  104 assertions, 0 failed; AC-14 got `422` with `[START_TOO_FAR_AHEAD, startAt]`.
- A second run on the same database → 49 of 104 assertions failed, as this ADR states.
- The Postman pre-request comments changed after these runs (comments only); not re-run.
