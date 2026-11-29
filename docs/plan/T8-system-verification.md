# T8 — System verification: concurrency over HTTP

- **Status:** Blocked on T6 · **Depends on:** T6 (can run in parallel with T7) · **Touches:**
  `tests/Keyloop.Scheduler.Api.Tests/Concurrency/`, `docs/verification/test-results.md`, `.gitignore`
  (`artifacts/`)
- **Design refs:** [`requirements.md`](../design/requirements.md) AC-7, NFR-1, NFR-4;
  [`architecture.md`](../design/architecture.md) §3.3, §3.4, §7; ADR
  [0005](../adr/0005-concurrency-per-dealership-lock-plus-exclusion-constraints.md) Verification,
  [0007](../adr/0007-data-access-dapper-dbup-migration-job.md) Verification (contention suite);
  [`data-model.md`](../design/data-model.md) §10.2, §12 (pool exhaustion), DM-1;
  [`capacity.md`](../design/capacity.md) C-16, C-18

## Goal and why

T4 proved the protocol with two deterministic sessions. This ticket proves it under **real
parallelism through the whole stack**:
- the 50-request burst (AC-7) and the cross-dealership races;
- the ADR 0007 contention suite and pool exhaustion;
- the measured latencies NFR-4 asks for.

It also replaces the estimate C-18 (time per turn) with a measurement, and it settles whether
`lock_timeout` 3000 ms and `Retry-After: 1` hold (data-model §10.2).

## Scope

**In:** the tests below, `Category=Concurrency`; JSON result artifacts under `artifacts/verification/`
(git-ignored); `docs/verification/test-results.md` written from them, with the machine description.

**Out:** product code changes. If a test here fails, the fix goes back to the ticket that owns the
code (T4–T6) as a bug, with its own failing test first.

## Implementation notes

- **Parallelism:** create N `HttpRequestMessage`s first, release them with one
  `TaskCompletionSource` gate, and send them with `Task.WhenAll` through `KeyloopApiFactory.CreateClient()`.
  Each task records its start, end, status and body. TestServer handles concurrent requests in
  process.
- **Arrangement for AC-7** ("one bay and one qualified technician left at 14:00"): Brake Service at
  D1 14:00–16:00. `TestData` inserts B1+T2 Oil 14:00–15:00 as the owner, so the free resources are
  bay B2 and technician T1 (the only one qualified for brakes). There are 50 distinct
  vehicles/customers (`TestData.AddCustomerWithVehicleAsync`) and 50 distinct keys, so no vehicle
  or key conflict hides the bay/technician contention.
- **Overlap check after each burst** (owner SQL): a self-join on `appointment` for the same bay /
  technician / vehicle with `tstzrange && tstzrange` → count 0.
- **Lock wait** is read from the captured `BookingOutcome` events (`LockWaitMs`). Turn time T ≈
  (max lock wait) / 49.
- **Results:** each test writes `artifacts/verification/<test>.json` with raw timings. Percentiles
  use nearest-rank.

## Workflow

```mermaid
sequenceDiagram
  participant T as Test (gate)
  participant A as API (in process)
  participant D as PostgreSQL
  T->>A: release 50 POSTs at once (Brake 14:00, 50 vehicles, 50 keys)
  A->>D: 50 transactions: SET LOCAL lock_timeout, lock D1 row
  D-->>A: one holder at a time (others wait)
  A->>D: holder 1: check, pick B2+T1, insert, commit
  D-->>A: holders 2..50: check → nothing free → rollback
  A-->>T: 1 × 201, 49 × 409 (no 503, no 5xx)
  T->>D: overlap self-join = 0 rows
  T->>T: record p50/p95/max latency, max lock wait, T ≈ max/49
```

## Acceptance criteria

1. **AC-7:** exactly one `201`; 49 `409 SLOT_UNAVAILABLE`, each listing at least one of
   `NO_BAY_AVAILABLE` / `NO_QUALIFIED_TECHNICIAN_AVAILABLE`; no `503`, no `5xx`; zero overlapping
   rows. Burst latency and lock waits are recorded. (V-06, NFR-1, NFR-4)
2. A D2 booking during a D1 burst or a D1 hold returns `201` with `LockWaitMs` < 50. (V-07, RF-4)
3. Same vehicle at D1 and D2 at once (20 rounds): each round gives one `201` and one
   `409 [VEHICLE_ALREADY_BOOKED]`, never `5xx`. (V-08)
4. Same key, different payloads at D1 and D2 at once (20 rounds): one `201` and one
   `422 IDEMPOTENCY_KEY_REUSED`, never `409` or `5xx`. (V-04)
5. 10 identical copies at once give 10 × `201` with identical bodies and one row. (arch §3.4)
6. The contention suite parts 1–5 pass as ADR 0007 Verification states them. (V-15)
7. Pool exhaustion across two dealerships, with the design's ratios: every response arrives within
   the 15 s HTTP timeout and is `201` or `503`. The status distribution and the slowest response
   are recorded. A `500` fails the test and raises DM-1 for the human. (V-32)
7a. Forced pool timeout: when waiting for a pooled connection outlasts the Npgsql `Timeout`, the
    caller gets a response within about that `Timeout` (not the HTTP timeout). The status and
    exception type are recorded; under the current DM-1 answer that's `500 INTERNAL_ERROR`. That
    settles the data-model assumption, and the result goes to the human as the DM-1 input. (V-48)
8. NFR-4: booking p95 < 500 ms and read p95 < 300 ms over the timed run, with numbers recorded.
   (V-42)
9. A client that disconnects mid-booking never causes a duplicate. The retry with the same key
   returns `201`, and exactly one row exists. (RF-5)
10. `docs/verification/test-results.md` records:
    - environment (OS, CPU, Docker version);
    - each measurement;
    - measured T against C-18, and whether 3000 ms gives ≥ 3× headroom;
    - whether `Retry-After: 1` is consistent with the measured clear time.

    (V-46, data-model §10.2)

## Test cases

All are `Category=Concurrency`. Factory settings are named where they differ from the defaults.

| ID | Given / When / Then | Traces to | Fails without because |
|---|---|---|---|
| T8-01 | **AC-7** arrangement above; 50 POSTs through the gate → 1 × `201` (B2/T1), 49 × `409` with an availability reason; 0 × `503`/`5xx`; overlap self-join 0; artifact with latencies and lock waits | AC 1, 10 | Any protocol break gives 500 or overlap |
| T8-02 | T8-01 run 3 times in a row (fresh reset each time) → same result each run | AC 1 | Flaky ordering |
| T8-03 | D1 lock held by the test (or T8-01 burst running); POST D2 Oil 09:00 → `201`, `LockWaitMs < 50`, latency < 500 ms | AC 2, V-07, RF-4 | Global lock |
| T8-04 | 20 rounds: V-x at D1 and V-x at D2, same interval, different keys, released together → per round {201, 409 VEHICLE_ALREADY_BOOKED} | AC 3, V-08 | Vehicle `23P01` → 500 |
| T8-05 | 20 rounds: key K-r at D1 (vehicle a) and D2 (vehicle b), released together → per round {201, 422 IDEMPOTENCY_KEY_REUSED} | AC 4, V-04 | `23505` → 500 |
| T8-06 | 10 identical requests (same key and payload) → 10 × `201`, `DeepEquals` bodies, 1 row | AC 5 | Copies inserted twice or 409 |
| T8-07 | **Contention 1:** `LockTimeoutMs=500`; the test holds D1's lock and releases it after 250 ms; one POST D1 → `201`; `0 < LockWaitMs < 500` | AC 6, V-15 | — |
| T8-08 | **Contention 2:** hold for 2000 ms; POST D1 → `503 BUSY` after 500–1500 ms; log `Busy`; no row for the key | AC 6, V-15 | Timeout not first |
| T8-09 | **Contention 3:** `LockTimeoutMs=500`, `MaxPoolSize=5`; hold D1; 8 POSTs D1 → 8 × `503`; a POST D2 sent during the burst → `201`, `LockWaitMs < 50` | AC 6, V-15 | Burst starves other dealerships |
| T8-10 | **Contention 4:** count app connections before T8-09's burst; after release: `PgActivity.CountIdleInTransactionAsync` = 0; app connections ≤ max(count before, `MaxPoolSize`); a D1 POST → `201`; hold again 1000 ms → the next POST → `503`, so the timeout is re-applied on reused connections. **AI call**, as in T4: ADR 0007's `SHOW lock_timeout` inside the transaction is proven by behaviour, because observing it directly needs a test hook in production code | AC 6, V-15 | Leaked transaction or setting |
| T8-11 | **Contention 5:** the request from T8-08, retried with the same key after the hold ends → `201` (nothing was stored for the busy attempt) | AC 6, V-15 | Busy stored the key |
| T8-12 | **Client disconnect:** hold D1's lock; send POST with a client token cancelled after 100 ms; release after 300 ms; retry the same key → `201`; exactly 1 row for the key | AC 9, RF-5 | Cancellation reaches the transaction (orphan or double) |
| T8-13 | **Pool exhaustion:** `MaxPoolSize=10`, `LockTimeoutMs=500`; hold D1 and D2; 15 POSTs to each at once → all statuses ∈ {201, 503}, all within 15 s; artifact with distribution and slowest time | AC 7, V-32, V-48 | Pool wait unbounded or 500 |
| T8-14 | **NFR-4:** 20 warm-up requests, then 200 sequential confirmed bookings (distinct vehicles; Oil Change slots at D1 and D2 on the open days 2027-01-11..2027-01-23, giving 12 days × 30 slots = 360 ≥ 200) and 200 `GET`s → p95 booking < 500 ms, read < 300 ms; artifact. Rejections don't count as bookings | AC 8, V-42 | — (measurement) |
| T8-15 | **Forced pool timeout:** `MaxPoolSize=2`, `ConnectTimeoutSeconds=1`, `LockTimeoutMs=2500`, `CommandTimeoutSeconds=5`, `Http:RequestTimeoutSeconds=15`; hold D1's lock; 4 POSTs D1 at once → the 2 queued for a connection respond in about 1–2 s; status and logged exception type recorded; the 2 holders → `503` | AC 7a, V-48 | — (settles the assumption) |
| T8-16 | From T8-01's artifact: burst clear time (first request start → last response) and max lock wait vs `Retry-After: 1` and the 3000 ms lock timeout → verdict recorded in `test-results.md` (recorded, not asserted) | AC 10, V-46 | — (measurement) |

## Steps

- [ ] Add `artifacts/` to `.gitignore`; add a `ParallelSender` helper and the overlap SQL to Api.Tests.
- [ ] Write T8-01 to T8-06 and run them. They should pass on T6's code. If one fails, stop: open a bug against the owning ticket, with a failing test there.
- [ ] Write T8-07 to T8-13 and T8-15, and run them.
- [ ] Write T8-14 and run it on an otherwise idle machine; compute T8-16 from T8-01's artifact.
- [ ] Write `docs/verification/test-results.md` from the artifacts (environment, numbers, T vs C-18, `Retry-After` and the `lock_timeout` headroom verdict, DM-1 observation).
- [ ] Run `scripts/verify.sh`: exit 0. Commit: `USC: T8 concurrency and system verification`.

## How to test

```bash
dotnet test tests/Keyloop.Scheduler.Api.Tests -- --filter-trait "Category=Concurrency"
ls artifacts/verification/          # one JSON per test
```

Expected: all T8 tests pass. `artifacts/verification/T8-01.json` shows 1 × 201, 49 × 409 and a
max lock wait well under 3000 ms.

Manual check: run T8-01 while watching
`docker stats` for the Testcontainers container: CPU spikes, then settles within about 1 s.

## Definition of done

- [ ] AC 1–10 (and 7a) hold; T8-01 to T8-16 pass or are recorded; results file written with real numbers (no "should").
- [ ] `project-code-review` in a fresh subagent (test diff + ADR 0005/0007 Verification + data-model §10.2) → no blocking findings; the reviewer checks the tests are deterministic where the design allows (gates and held locks, not sleeps, except the deliberate hold durations).
- [ ] AGENTS.md §8 report. Collaboration-log entry with C-18 measured, assumptions updated (data-model §10.2 lock-timeout assumption, contract `Retry-After` assumption, DM-1 answer) for the human to confirm.
