# T9 — Hand-off (Phase 5)

- **Status:** Done; Phase 5 signed off by the human (2026-12-02), with follow-ups that are now
  complete: F-T9-1 fixed (AC 5), assumption decisions applied (AC 8), F-T9-2 investigated (cause not
  established), README checked again, clean-clone default path run. T8's interim results are used
  as final, at the human's request. The follow-ups also touched `tests/…Persistence.Tests/` (F-T9-1)
  and `docs/design/` (assumption statuses), with the human's approval · **Depends on:** T7, T8 · **Touches:**
  `tests/Keyloop.Scheduler.Api.Tests/Verification/`, `README.md`, `docs/verification/`,
  `docs/ai-collaboration.md`
- **Design refs:** [`requirements.md`](../design/requirements.md) NFR-2, NFR-5, NFR-8; ADR
  [0006](../adr/0006-container-based-local-runtime.md) Verification;
  [`data-model.md`](../design/data-model.md) §12 (plans at volume), assumptions (storage per row);
  [`capacity.md`](../design/capacity.md) §2.5, C-11; AGENTS.md §3 Phase 5, §8

## Goal and why

Phase 5 asks for test results, known limitations and final docs, then human sign-off. This ticket
runs the checks that need the finished system: durability across a restart, query plans and storage
at realistic volume, and a clean-clone run. It then writes the README and the final verification
report a reviewer reads first.

## Scope

**In:**
- NFR-2 durability test, volume fixture, `EXPLAIN` and storage measurement, clean-clone script.
- `README.md`: what it is, run, test, example requests, layout, links to the design.
- `docs/verification/test-results.md`: completes T8's file.
- `docs/verification/known-limitations.md`.
- Proposals to move open assumptions to confirmed or rejected, for the human to approve.

**Out:** new features. Anything found here that needs code is a bug against its owning ticket.

## Implementation notes

- **Durability (NFR-2):**
  1. Book through `KeyloopApiFactory` and get a `201`.
  2. Dispose the factory, then restart the PostgreSQL container with Testcontainers' stop and start.
     This keeps the same container and its data directory. The mapped host port can change.
  3. Wait for readiness. Build a **new** `KeyloopApiFactory` from the container's connection string after
     the restart. That also proves durability across an application restart.
  4. `GET` the ID → `200` with the same body.

  This is the only test that restarts the server, so it uses its own `PostgresFixture` instance,
  not the shared one.
- **Volume fixture** (`Category=Volume`, opt-in): as the owner, `generate_series` inserts
  appointments sized from capacity §2.5. The target row count is taken from that section and written
  in the test. They are spread over dealerships, bays, technicians and 3 years, with no overlaps.
  This is done by construction: one slot grid per bay, where each bay-slot gets its own technician
  and vehicle drawn round-robin, so no constraint fires. Then `ANALYZE`.
- **Plans:**
  - `EXPLAIN (FORMAT JSON)` of statement 8 (both branches) and statement 1, with realistic
    parameters;
  - assert that the plan uses `appointment_dealership_period_ix` for the dealership branch, an index
    for the vehicle branch, and `appointment_idempotency_key_uq` for the key lookup, with no `Seq Scan`
    on `appointment`;
  - record the plan text.
- **Storage:** `pg_total_relation_size('scheduler.appointment') / count(*)` → bytes per row, compared
  with C-11 (~1 KB).
- **Clean clone** (`scripts/clean-clone-check.sh`):
  1. `git clone` into a temp dir and copy `.env.example` to `.env` with generated throwaway passwords.
  2. `docker compose up -d --build`, then wait for the API (poll `GET /openapi/v1.json` until 200).
  3. POST the README example booking → expect `201`.
  4. `docker compose down -v`.

## Workflow

```mermaid
flowchart TD
  a[T1–T8 merged, verify.sh green] --> b[durability restart test]
  a --> c[volume fixture → EXPLAIN + storage]
  a --> d[clean-clone script]
  b & c & d --> e[test-results.md complete]
  e --> f[README + known limitations]
  f --> g[assumption status proposals]
  g --> h{Human sign-off}
  h -- changes --> f
  h -- approved --> i[Log Phase 5 sign-off]
```

## Acceptance criteria

1. After a confirmed booking and a database restart, the appointment is still returned unchanged.
   (V-41, NFR-2)
2. At capacity volume, statement 8 and the replay lookup use the intended indexes; plans are
   recorded. (V-33)
3. Bytes per appointment row are measured and compared with C-11, with the verdict recorded. (V-34)
4. From a clean clone, `docker compose up` plus the README example booking returns `201`, and the
   README steps work as written. (V-11, NFR-8, ADR 0006)
5. No literal passwords in committed files (re-run of T2-12). The API container started under
   Compose in T9-05, so the T6 startup zone check passed inside the real image. That's the owning
   check for V-49. (V-12, V-49)
6. `README.md` covers prerequisites (Docker, .NET SDK 10.0.201), `cp .env.example .env`,
   `docker compose up`, `scripts/verify.sh`, example requests and responses, the project layout
   (link to code-layout) and design links.
7. `known-limitations.md` lists at least:
   - no authentication (R-1);
   - single instance (NFR-5);
   - fixed durations and no shifts (A-1, A-8);
   - no cancellation;
   - pool exhaustion behaviour (DM-1 result);
   - laptop-measured latency;
   - appointment purge not implemented (capacity R-6);
   - the `init: true` startup-exit check runs by hand, not in CI (AC 9).
8. Every assumption still `open` in the design docs has a proposed status, each backed by a test
   result. The human approves the edits to approved docs.
9. A .NET service whose startup fails ends its container: `scripts/check-startup-exit.sh` exits 0
   (`init: true` in `docker-compose.yml`, PR #10). This is a manual hand-off check, not part of
   `verify.sh` or CI. It builds both images and needs Docker and a `.env`. CI runs only
   `verify.sh`, and on 2026-11-30 the human chose a manual check over a CI job. Without it, a
   change that drops `init: true` passes CI.

## Test cases

| ID | Level | Given / When / Then | Traces to | Fails without because |
|---|---|---|---|---|
| T9-01 | Integration | Book → dispose factory → restart container → new factory with the new connection string → `GET` → `200`, body equal | AC 1, V-41 | Confirmed before commit |
| T9-02 | Volume | Volume loaded; `EXPLAIN` statement 8 → dealership branch uses `appointment_dealership_period_ix`; no `Seq Scan` on `appointment` | AC 2, V-33 | Index or query shape mismatch |
| T9-03 | Volume | `EXPLAIN` statement 1 → `appointment_idempotency_key_uq` | AC 2, V-33 | — |
| T9-04 | Volume | Bytes per row recorded; compared with C-11 (recorded, not asserted) | AC 3, V-34 | — (measurement) |
| T9-05 | Script | `scripts/clean-clone-check.sh` → prints `201` and exits 0 | AC 4, V-11 | Missing file in repo, broken Compose |
| T9-06 | Script | `git grep` from T2-12 → no hits | AC 5, V-12 | — |
| T9-07 | Review | A second person (or a fresh subagent) follows the README literally on a clean clone | AC 6 | README drift |
| T9-08 | Script | `scripts/check-startup-exit.sh` → `api` and `migrator` each exit after a forced startup crash; prints `STARTUP EXIT CHECK PASSED`, exits 0. Record the platform (linux/arm64 or linux/amd64) | AC 9 | `init: true` removed or missing on a service: the crashed process stays running at full CPU |

## Steps

- [x] Write T9-01, run (pass expected; a failure is a bug against T4).
- [x] Write the volume fixture and T9-02 to T9-04; run with `--filter-trait "Category=Volume" --explicit only` in `Persistence.Tests` (see the implementation record); record the plans and sizes.
- [x] Write `scripts/clean-clone-check.sh`; run T9-05, T9-06 and T9-08 (T9-06's two hits fixed: F-T9-1).
- [x] Write the README, `known-limitations.md`, and complete `test-results.md`.
- [x] Run T9-07 with a fresh subagent given only the README and a clean clone.
- [x] List assumption status proposals; ask the human; apply the decisions and log them (test-results §9, 2026-12-02).
- [x] Run `scripts/verify.sh`: exit 0. Local commits on `phase5-t9-hand-off`.

## How to test

```bash
./scripts/verify.sh
dotnet test --project tests/Keyloop.Scheduler.Persistence.Tests --filter-trait "Category=Volume" --explicit only
./scripts/clean-clone-check.sh
./scripts/check-startup-exit.sh
```

Expected: verify passes; Volume tests pass and print plans; the clean-clone script ends with
`booking: 201` and exits 0; the startup-exit check prints `STARTUP EXIT CHECK PASSED` and exits 0.

## Definition of done

- [x] AC 1–9 hold; T9-01 to T9-08 run, with results in `test-results.md`. AC 5 after the F-T9-1 fix; AC 8 with the human's decisions.
- [x] Final `project-code-review` of the whole branch in a fresh subagent (requirements + all ADRs + design docs) → no blocking findings.
- [x] AGENTS.md §8 report as the closing section of `test-results.md`.
- [x] Human sign-off logged (AGENTS.md §3 Phase 5): 2026-12-02, decision log and Entry 31.

## Implementation record

- **Date:** 2026-12-02. Branch `phase5-t9-hand-off`, local commits only.
- **T8 not finished:** asked how to proceed, the human chose to treat T8's interim results as final
  and list what T8 left open as known limitations (L-9, L-10, L-14).
- **Results:** [`test-results.md`](../verification/test-results.md) section 8; the assumption
  proposals are section 9 and the §8 report section 10.

### Test cases → evidence

| ID | Where | Result (2026-12-02) |
|---|---|---|
| T9-01 | `Api.Tests/Verification/DurabilityTests.cs` | Pass. Fails with `404` if the restart replaces the container, and on its settings check without the durable fixture |
| T9-02 | `Persistence.Tests/Volume/VolumeTests.cs` | Pass. Fails with statement 8 in the `OR` form |
| T9-03 | same | Pass. Fails with a `lower(idempotency_key)` lookup |
| T9-04 | same | 870 bytes per row, within C-11 (recorded) |
| T9-05 | `scripts/clean-clone-check.sh` | `booking: 201`, exit 0 (with `CLEAN_CLONE_API_PORT=18080`) |
| T9-06 | `git grep` from T2-12 | First 2 hits, both test markers (F-T9-1). Markers now generated at run time (human's choice, 2026-12-02): no hits |
| T9-07 | fresh subagent on a clean clone | Every README step worked as written. Four README gaps fixed afterwards. Its first `verify.sh` run failed on T8-15 (F-T9-2); the second passed |
| T9-08 | `scripts/check-startup-exit.sh` | `STARTUP EXIT CHECK PASSED`, linux/arm64, both exit code 134 |

### Where the work differs from this ticket

| What | Difference | Why |
|---|---|---|
| T9-02 to T9-04 | In `Persistence.Tests/Volume/`, not `Api.Tests/Verification/` | They must `EXPLAIN` the real `Sql.Overlapping` and `Sql.FindByKey`, which are internal to Persistence and visible to `Persistence.Tests` only. Copying the SQL into a test would let it drift |
| Volume tests | `[Fact(Explicit = true)]`; run with `--explicit only` as well as the trait filter | "Opt-in" (ADR 0009 decision 9): `verify.sh` runs every category, and an explicit test is reported as skipped there (3 skips) without loading any data. The data is built on first use, not when the class fixture is created |
| Volume size | 1.31 M rows (capacity §2.5's hot set) at the density of capacity §2.1, over 3 years at 28 dealerships | The 3-year table at 1,000 dealerships is 46.8 M rows, ~48 GB |
| Plans | `EXPLAIN (ANALYZE, BUFFERS)` | Shows actual rows and timings as well as the plan |
| T9-05 | `CLEAN_CLONE_API_PORT` writes a `docker-compose.override.yml` (`!override`) in the clone | Port 8080 was taken by the human's own stack on this machine. With the default, the README's Compose file runs unchanged |
| T9-08 | Run from a throwaway clone, under its own project name | The script rebuilds and retags the project's images, and the human's stack uses those names |
| `VerificationArtifact` | Moved from `Api.Tests/Concurrency` to TestSupport | Both test projects write artifacts |
| `PostgresFixture.RestartAsync`, `WithDurableSettings` | New, in TestSupport | T9-01 needs them; outside the ticket's "Touches" list. Testcontainers runs PostgreSQL with `fsync` and `synchronous_commit` off, so T9-01 turns them back on (found after the review) |
