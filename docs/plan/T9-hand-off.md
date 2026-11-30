# T9 — Hand-off (Phase 5)

- **Status:** Blocked on T7, T8 · **Depends on:** T7, T8 · **Touches:**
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

- [ ] Write T9-01, run (pass expected; a failure is a bug against T4).
- [ ] Write the volume fixture and T9-02 to T9-04; run with `--filter-trait "Category=Volume"`; record the plans and sizes.
- [ ] Write `scripts/clean-clone-check.sh`; run T9-05, T9-06 and T9-08.
- [ ] Write the README, `known-limitations.md`, and complete `test-results.md`.
- [ ] Run T9-07 with a fresh subagent given only the README and a clean clone.
- [ ] List assumption status proposals; ask the human; apply the approved ones and log them.
- [ ] Run `scripts/verify.sh`: exit 0. Commit: `USC: T9 hand-off`.

## How to test

```bash
./scripts/verify.sh
dotnet test tests/Keyloop.Scheduler.Api.Tests -- --filter-trait "Category=Volume"
./scripts/clean-clone-check.sh
./scripts/check-startup-exit.sh
```

Expected: verify passes; Volume tests pass and print plans; the clean-clone script ends with
`booking: 201` and exits 0; the startup-exit check prints `STARTUP EXIT CHECK PASSED` and exits 0.

## Definition of done

- [ ] AC 1–9 hold; T9-01 to T9-08 run, with results in `test-results.md`.
- [ ] Final `project-code-review` of the whole branch in a fresh subagent (requirements + all ADRs + design docs) → no blocking findings.
- [ ] AGENTS.md §8 report as the closing section of `test-results.md`.
- [ ] Human sign-off logged (AGENTS.md §3 Phase 5).
