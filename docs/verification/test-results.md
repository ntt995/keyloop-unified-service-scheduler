# Test results

- **Date:** 2026-11-30. **Updated:** 2026-12-02, with the results after the BUG-1 fix, then with
  the T9 hand-off checks (section 8) and the closing report (section 10). **Updated:** 2026-12-03, with the
  6-month booking horizon (section 11).
- **Status of T8 (sections 1–7):** interim results, used as final at the human's request
  (2026-12-02). T8-04 failed on the product code at the time
  ([BUG-1](#bug-1-a-same-vehicle-race-can-answer-500)). It is fixed under ADR 0011 (PR #12). The
  tables below are the runs before the fix; the results after it are under BUG-1. What T8 left
  open is in section 7 and in [`known-limitations.md`](known-limitations.md) (L-9, L-10, L-14).
- **Scope:** [`T8-system-verification.md`](../plan/T8-system-verification.md), T8-01 to T8-16;
  [`T9-hand-off.md`](../plan/T9-hand-off.md), T9-01 to T9-08.

## 1. Environment

| Item | Value |
|---|---|
| Machine | Apple M3, 8 cores, 24 GiB, arm64 |
| OS | macOS 26.7.1 |
| Docker | Docker Desktop 4.100.1, engine 29.9.3; VM with 8 CPUs, 11.8 GiB, kernel 7.0.14-linuxkit |
| Database | `postgres:18` (18.7), Testcontainers |
| .NET SDK | 10.0.201 |
| API under test | In process (`WebApplicationFactory`/TestServer): no network between client and API |
| Load on the machine | **Not idle.** Load average about 7.5 on 8 cores, read just after the measured runs |

These numbers are evidence for this machine, not a production guarantee (ADR 0009 decision 6).

**Measured runs:** three runs, each of all 15 T8 tests, in Release:

```bash
dotnet test --project tests/Keyloop.Scheduler.Api.Tests -c Release --filter-trait "Category=Concurrency"
```

Results: 14/15 (T8-04 failed: BUG-1), 15/15, 15/15. Each test writes
`artifacts/verification/<test>.json` (git-ignored). T8-16 is worked out inside the T8-01 test from
the same burst.

## 2. Results by test

Ranges cover the three Release runs.

| Test | Result | Observed |
|---|---|---|
| T8-01 | Pass | 1 × `201` (B2/T1), 49 × `409`, no `503` or `5xx`, 0 overlapping pairs |
| T8-02 | Pass | The same in all 3 rounds of each run |
| T8-03 | Pass | D2 `201` in 7.8–23.2 ms, lock wait 0 ms, while a D1 booking waited for D1's lock |
| T8-04 | **Fail, intermittent** | BUG-1. 1 of 3 Release runs had one `500` |
| T8-05 | Pass | 20 × `201` and 20 × `422`; the unique key decided 19 of 20 rounds |
| T8-06 | Pass | 10 × `201`, equal bodies, 1 row, outcomes 1 `Confirmed` and 9 `Replayed` |
| T8-07 | Pass | `201`, lock wait 258–273 ms (timeout 500 ms) |
| T8-08 | Pass | `503 BUSY` after 505–516 ms, no row |
| T8-09 | Pass | D1: 8 × `503`. D2: `201`, lock wait 0 ms, latency 509–534 ms (see below) |
| T8-10 | Pass | Connections 1 → 5 (pool maximum 5), none idle in a transaction; next booking `201`; held again → `503` after 508–518 ms, on a reused connection |
| T8-11 | Pass | `Busy`, then the same key → `201`, 1 row |
| T8-12 | Pass | After the disconnect the booking still waited; outcomes `Confirmed` and `Replayed`, 1 row |
| T8-13 | Pass | 30 × `503`, slowest 2552–2574 ms. No `201` is possible, because both locks stay held |
| T8-15 | Pass, [changed setting](#5-where-the-tests-differ-from-the-ticket) | Queued requests: `500 INTERNAL_ERROR` after 1013–1078 ms. Holders: `503` after 2514–2516 ms, and once 5022 ms (F-1) |
| T8-14, T8-16 | Pass / recorded | Section 3 |

- **T8-09:** D2 never waits for a lock, but it does wait for a pooled connection: its latency is
  about one lock timeout while the D1 burst holds all 5. The pool here is deliberately smaller
  than the burst.
- **The overlap count can't be non-zero.** The exclusion constraints forbid those rows. The real
  evidence for the lock protocol is that every loser got an availability reason.
- **The race tests reach the race.** According to the server log, the database constraint decided
  14–19 of 20 rounds in T8-04 and 19 of 20 in T8-05.

## 3. Measurements

### AC-7 burst (50 requests)

| Bursts (3 Release runs) | Clear time | Latency p95 | Lock wait p95 | Max lock wait |
|---|---|---|---|---|
| T8-01 (one per run, almost cold pool) | 95–189 ms | 93–185 ms | 39–102 ms | 40–106 ms |
| T8-02 round 1 (one per run) | 130–182 ms | 128–179 ms | 51–57 ms | 53–58 ms |
| T8-02 rounds 2–3 (warm pool) | 55–66 ms | 53–64 ms | 30–44 ms | 31–45 ms |

Earlier **Debug** runs of the same tests were much slower and more variable: clear time up to
596 ms, max lock wait up to 524 ms, and a T8-01 latency p95 up to **478 ms**, close to the 500 ms
target.

### Time per turn (capacity C-18: 5–20 ms, assumed)

The request that waited longest had at most 49 turns ahead of it, so the average turn is **at least
max wait / 49**. The 50 turns happen one after another within the burst, so it is **at most clear
time / 50**.

- Release, 12 bursts: between **0.6–2.2 ms** (lower bound) and **1.1–3.8 ms** (upper bound). That
  is below C-18's range.
- Slowest Debug burst: between about 10.7 and 11.9 ms, inside C-18's range.

### `lock_timeout` 3000 ms and `Retry-After: 1` (V-46)

- **Headroom in a burst:** the largest wait was 106 ms in Release (28×) and 524 ms in any run
  (5.7×). The 3× headroom of data-model §10.2 held in every burst.
- **`Retry-After: 1`:** consistent with what was measured. Every burst cleared in under 1 s
  (worst 596 ms).
- Both statements are about bursts where each holder lets go quickly. When a lock is stuck, see F-1.

### NFR-4 (T8-14: 200 bookings, then 200 reads, in sequence)

| | p50 | p95 | max | Target p95 |
|---|---|---|---|---|
| Booking | 2.6–3.8 ms | 3.6–16.4 ms | 5.4–61.3 ms | < 500 ms: met |
| Read | 0.3–0.4 ms | 0.4–0.6 ms | 0.5–0.9 ms | < 300 ms: met |

The ticket asks for an otherwise idle machine, and this one wasn't (section 1). One request at a
time doesn't show latency under contention. The burst table does.

## 4. Findings

### BUG-1: a same-vehicle race can answer `500`

- **Owner:** T4 (Persistence error mapping). **Breaks:** AC 3 of T8, V-08, and the AC-9 variant of
  ADR 0005, which promise `409 VEHICLE_ALREADY_BOOKED`.
- **What happens:** two bookings for one vehicle, at D1 and D2, at the same moment. Sometimes the
  loser gets `500 INTERNAL_ERROR` after about 1 s. Logged: `BookingDatabaseError`, SQLSTATE
  **`40P01` deadlock detected**, "while checking exclusion constraint", at statement 9.
- **Not a double booking:** every affected round stored exactly one row (NFR-1 holds).
- **How often:** in 20 Debug runs of T8-04, 7 failed; 8 of 400 rounds (2%).
- **Root cause:** an exclusion constraint is checked *after* the row is in the index. Both inserts
  can get there, find each other's uncommitted row, and wait for each other. PostgreSQL's own
  source comment in
  [`execIndexing.c`](https://github.com/postgres/postgres/blob/REL_18_STABLE/src/backend/executor/execIndexing.c)
  says so: "They will find each other's tuple, and both try to wait for each other. The deadlock
  detector will detect that, and abort one of the transactions." `InsertErrorMapper` has no case
  for `40P01`, so it's treated as unexpected.
- **Why it was missed:** ADR 0007 assumed exclusion checks wait like unique checks. T4-14 forces a
  one-way wait, which does end in `23P01`.
- **Failing test:** `BookingDeadlockTests` in `Persistence.Tests` forces the same cycle. It failed
  5 of 5 runs with `40P01`. It expects the outcome the contract promises today, so its assertion
  follows whatever is decided below.

**Decision (2026-12-02):** the human chose option A and accepted
[ADR 0011](../adr/0011-insert-deadlock-is-a-vehicle-conflict.md). The fix is in PR #12, together
with the design-document edits ADR 0011 lists.

**Result after the fix (2026-12-02, same machine):**
- `BookingDeadlockTests` passes (it failed 5 of 5 before). Mutation check: with the insert-only
  condition removed from `BookingTransaction`, its new test for a deadlock outside the insert
  fails; the other two still pass.
- T8-04 in Debug, 20 runs: 20 of 20 passed (7 of 20 failed before). The last run had a `409`
  that took 1025 ms, the deadlock wait, so the race was reached in that run. The earlier runs
  didn't record how many rounds ended in a deadlock, so only that run shows it.
- `scripts/verify.sh`: exit 0, 561 tests, none failed, 0 warnings. A later run failed once: in
  `BookingDeadlockTests` PostgreSQL aborted the test's own second session instead of the booking
  (which side is aborted is unspecified). The tests passed 15 of 15 on their own, so it needs a
  busy machine. The test's second session first got a 500 ms delay, which only made the order
  likely. PR review (2026-12-02) asked for a deterministic order, so the second session now sets
  `deadlock_timeout` to 30 s for its own transaction and the delay is gone: it can't check first,
  and the booking's check finds the cycle. Then: 5 of 5 on their own.
- T8-04 and T8-05 now also record `roundsEndedInADeadlock` from the server log. One run of each
  (Release): T8-04 18 of 20 rounds decided by the constraint and 1 by a deadlock (the
  `InsertDeadlock` path); T8-05 19 and 0. T8-05's 0 says nothing about ADR 0011's open
  assumption that same-key bookings can't deadlock: its two bookings use different vehicles,
  bays and technicians, so neither insert can wait in an exclusion index. T4-25 pins that
  assumption.
- Independent review (`project-code-review`, fresh subagent): approve with changes, nothing
  blocking. Open from it: no test for a deadlock combined with a failed rollback (the path is shared
  with the `23P01` one and is covered there), and `code-layout.md` still lists the old
  `Classify` signature (an approved document, so it waits for the human). The signature was
  updated later, with the human's approval (collaboration log, Entry 27).
- ADR 0011 (Consequences) says the burst tests "aren't committed yet". They were committed later,
  in PR #12. The ADR is Accepted, so it isn't edited (AGENTS.md §5).
- Not re-run: the full T8 suite and the other mutation checks (M1 to M10), because the rest of T8
  is still open.

The options as they were presented:

| Option | For | Against |
|---|---|---|
| **A. Treat `40P01` on the insert like the vehicle `23P01`:** roll back, look the key up, else `VEHICLE_ALREADY_BOOKED` | Smallest change; keeps the contract. The lock serialises inserts within a dealership, and this cross-dealership vehicle race is the only cycle observed | A deadlock error names no constraint (`null` in the log), so the cause is inferred. If the other booking then failed, the answer would be wrong |
| B. Map it to `503 BUSY` | Claims nothing unverified; a retry with the same key gets the real answer | The loser no longer gets `409` first time; widens what "busy" means |
| C. Also lock the vehicle, after the dealership | Removes the race; the loser sees the committed row in statement 8 | Replaces part of the ADR 0005 lock protocol; new lock object or privilege |
| D. Retry the transaction once | Loser gets the right answer | Contradicts ADR 0007 rule 3 (no automatic retry) |

Recommendation: **A**.

### F-1: `lock_timeout` doesn't limit a queued booking's total wait

- **Observed:** with `lock_timeout` 500 ms, waits of about 1000 ms (T8-09). With 2500 ms, 5012 and
  5022 ms (T8-15).
- **Cause, seen in `pg_locks`:** a second booking in the queue first waits for a **tuple** lock
  behind the first, then for the holder's **transaction ID**. `lock_timeout` applies to each
  acquisition separately (ADR 0007 Context says this), so the timer starts again. In a direct
  two-session probe with 2000 ms, the first waiter failed after 2014 ms and the second after
  3556 ms. `lock_timeout` guarantees no total; 2× is the most observed.
- **Effect 1, a broken promise under a valid configuration:** ADR 0007 rule 2a concludes that
  `55P03` always comes first if the lock timeout is below the command timeout, and the start-up
  check enforces only that. Through the API with lock 2000 ms, command 3 s and request 15 s
  (accepted at start-up), with D1's lock held and a second booking sent 500 ms after the first
  blocked: first `503` after 2038 ms, **second `500` after 3031 ms** (`NpgsqlException`, inner
  `TimeoutException`, "Exception while reading from stream").
- **Shipped defaults are safe for that:** 2 × 3 s is below the 10 s command timeout.
- **Effect 2, design wording:** "a waiter holds its connection for at most the lock timeout"
  (ADR 0007 rule 2a) and the "known limit" of data-model §10.2 don't hold.
- **At shipped values** (pool 80, lock 3 s, connect 5 s), two 50-request bursts at D1 and D2,
  3 rounds each:
  - locks free: 3 × `201` and 97 × `409` per round, slowest 81–181 ms, max lock wait 62 ms;
  - both locks stuck: 100 × `503`, **no `500`**, max lock wait about **6.0 s**, slowest response
    about **9.1 s**, 22 of 100 over 4 s.
- The `pg_locks`, API and shipped-value results came from temporary probes in Release or Debug
  that aren't committed.
- **Options, if it is ever fixed:** at least require 2 × lock timeout < command timeout at start-up
  and correct the wording; or also bound the whole statement (e.g. `statement_timeout`). Either
  changes accepted concurrency rules. **Human decision, 2026-12-02:** accepted as a known
  limitation (L-10); not fixed.

### DM-1 input (pool timeout, V-48)

- **Assumption settled:** Npgsql's `Timeout` does limit the wait for a pooled connection. With
  1 s, queued requests failed after 1013–1078 ms.
- The exception is `Npgsql.NpgsqlException` with inner `System.TimeoutException`, message "The
  connection pool has been exhausted, either raise 'Max Pool Size' (currently 2) or 'Timeout'
  (currently 1 seconds) in your connection string."
- **The exception type can't identify it.** A command timeout has the same two types (F-1,
  effect 1). Only the message text differs, and Npgsql doesn't promise that text. DM-1 maps pool
  exhaustion to "busy" only if it can be told apart reliably, so this supports keeping the `500`.
- No `500` came from pool exhaustion in T8-13, or in the shipped-value probe above.

## 5. Where the tests differ from the ticket

| Test | Difference | Why |
|---|---|---|
| T8-12 | The client cancels once its booking is seen waiting, not after a fixed 100 ms. The cancelled call is awaited after the lock is released | A fixed delay might cancel before the transaction. TestServer doesn't complete a cancelled call until the server request ends, so awaiting it earlier kept the lock held until the booking timed out |
| T8-15 | Command timeout 6 s, not 5 s | F-1: a holder can take 2 × 2500 ms, which races a 5 s command timeout |
| T8-16 | Computed inside the T8-01 test | Avoids one test depending on another having run first |
| T8-03, T8-07, T8-08, T8-09, T8-14, T8-15 | The wall-clock thresholds are recorded in the artifacts, not asserted: D2 lock wait 0–49 ms and latency < 500 ms, lock wait < timeout, 500–1500 ms for `BUSY`, the 2.5–5.5 s and 0.9–2 s upper bounds, p95 < 500 / 300 ms. Lower bounds that prove the timeout ended the wait stay | These tests run in the PR gate (`verify.sh`, Verify .NET) on shared runners, where a slow runner would fail a correct change (PR #12 review). The behaviour that makes each number meaningful is still asserted: `201` where a wait past the timeout would be `BUSY`, `BUSY` where a missing timeout would be `201`. ADR 0009 decision 6: the numbers are evidence for this machine |
| T8-04, T8-05 | Also record how many rounds the constraint decided | Shows the race was reached. Needed `PostgresFixture.ReadServerLogAsync` in TestSupport, outside the ticket's "Touches" list |

## 6. Can the tests fail? (mutation checks)

Each row is one temporary change to product code, one Debug run of the 15 tests, then the file
restored. None is committed. M4 (a session-wide `SET`) was dropped before running.

| Change | Tests that failed because of it |
|---|---|
| M1: no dealership lock | T8-02, 03, 06, 07, 08, 09, 10, 11, 12, 13, 15. **T8-01 passed** |
| M2: one lock for all dealerships | T8-03, 09 |
| M3: no `lock_timeout` | T8-08, 09, 10, 11, 13, 15 |
| M5: vehicle `23P01` unmapped | T8-04 |
| M6: key `23505` unmapped | T8-05 |
| M7: no key check under the lock | T8-06 |
| M8: client's token reaches the lock wait | T8-12 |
| M9: connect timeout not applied | T8-15 |
| M10: pool size not applied | T8-09, 10, 15 |

- T8-04 also failed under M1, M3, M7 and M10. Those changes don't explain it, and it fails without
  any change (BUG-1), so they aren't counted.
- **Open weakness in T8-01:** it passed without the lock in the one M1 run. A likely reason, not
  verified: with an almost cold pool the first booking commits while the others are still opening
  connections. T8-02's repeated rounds did catch M1.
- No mutation was run for T8-14, which is a measurement with two thresholds.

## 7. Still open

1. Re-run the whole T8 suite on the BUG-1 fix. BUG-1 itself is decided (ADR 0011) and fixed
   (PR #12).
2. ~~Decide F-1 and DM-1.~~ Both accepted as known limitations (human, 2026-12-02; L-10, L-9).
   DM-1's design question stays open in data-model §13: the `500` is accepted, not decided as the
   answer.
3. Make T8-01 reliably contend (for example, fill the pool first), and repeat M1.
4. `scripts/verify.sh` exit 0, the `project-code-review` pass, the collaboration-log entry, and the
   T8 commit.
5. Repeat T8-14 on an idle machine.

## 8. Hand-off checks (T9)

Same machine as section 1 (2026-12-02): Apple M3, macOS 26.7.1, Docker Desktop engine 29.9.3,
.NET SDK 10.0.201, `postgres:18` (18.7). The machine was busy (load average 4–6) while these ran.

| Test | Result | Observed |
|---|---|---|
| T9-01 durability (NFR-2, V-41) | Pass | Server with the Compose durability settings (`fsync`, `synchronous_commit` on; see below). `201`; the app disposed; PostgreSQL stopped and started in the same container (`pg_postmaster_start_time()` later than before); a new app → `GET` `200`, body equal to the `201` body (JSON compare) |
| T9-02 statement 8 at volume (V-33) | Pass | Dealership branch: Bitmap Index Scan on `appointment_dealership_period_ix`, 10 rows. Vehicle branch: Index Scan using `appointment_vehicle_no_overlap`. No Seq Scan on `appointment`. Execution 0.03 ms |
| T9-03 replay lookup at volume (V-33) | Pass | Index Scan using `appointment_idempotency_key_uq`, 1 row. Execution 0.07–0.09 ms |
| T9-04 storage per row (V-34) | Recorded | **870 bytes per appointment**, under C-11's 1 KB. Details below |
| T9-05 clean clone (V-11, NFR-8) | Pass | **Default path** (port 8080, no override file), after the human asked for it: inside a throwaway `docker:dind` container (its own Docker daemon and ports, empty build cache: base images pulled, restore and publish run) → `booking: 201`, `CLEAN CLONE CHECK PASSED`, 44 s; and on the host once the human's stack had stopped and 8080 was free → the same, 9 s. Earlier, `scripts/clean-clone-check.sh` with `CLEAN_CLONE_API_PORT=18080` (the human's own stack had 8080): clone of `ef88f96`, generated `.env`, `docker compose up -d --build`, `booking: 201` (B1/T1), `CLEAN CLONE CHECK PASSED`, then nothing of the project left (containers, volume, network, images). The first run stopped at its own `.env` check, which also matched the comment lines of `.env.example`; fixed before the passing run. Docker's build cache was warm |
| T9-06 no literal passwords (V-12) | Pass, after a fix | First run: 2 hits, both test markers (finding F-T9-1 below). After the human chose to generate the markers at run time: no hits |
| T9-07 README followed literally (AC 6) | Pass, with README fixes | **Second check, after the human asked for it:** another fresh subagent followed the edited README on a clean clone of `99aa2ae`, using its port-8080 override section. All 12 steps matched; `verify.sh` passed (565 tests: 562 passed, 3 skipped). It found six small gaps (no commands for the replay and reused-key cases, which URLs the port override changes, where all seed IDs are, the expected skip count, the second Kerberos log line, the fixed keys in the examples), fixed afterwards and not followed again. **First check:** a fresh subagent followed the README on a clean clone of `941d8b6` (port 18080 through an override file, the only deviation). Run, book, replay, key reuse (`422`), fetch (`200`) and the `409` all matched the README. `verify.sh`: first run **failed** on T8-15 (F-T9-2), second run passed (565 tests: 562 passed, 3 skipped). README fixed afterwards: the .NET SDK is needed for the tests, how to use another port, the expected `libgssapi_krb5` log lines, and that responses are shown formatted |
| T9-08 startup exit (AC 9) | Pass | `STARTUP EXIT CHECK PASSED` on **linux/arm64**: `api` and `migrator` each exited with code 134 after a forced startup crash. Run from a throwaway clone with its own project name, so the human's stack and images were untouched; its images were removed afterwards |

### Volume data (T9-02 to T9-04)

- **How much:** 1,310,400 appointments: capacity §2.5's hot set (1.3 M), with each dealership as
  busy as capacity §2.1 says (50 a day over 10 bays and 12 technicians, 2,400 vehicles), over 3
  years of 312 operating days at 28 dealerships. The full 3-year table at 1,000 dealerships
  (46.8 M rows, ~48 GB) is too big for a test. What the plans depend on is a dealership's density
  and the table's size, and both are realistic here.
- **How:** one `generate_series` statement per table as `scheduler_owner`, in an isolated database,
  day by day, then `ANALYZE`. No constraint fires: in each slot the 10 bays get 10 different
  technicians and 10 different vehicles. Load time: 103–127 s (Debug runs).
- **Parameters:** the app's role (`scheduler_app`), the real `Sql.Overlapping` and `Sql.FindByKey`
  text and the app's parameter types. Statement 8 asks for a busy slot (10:00–11:00 UTC on
  Wednesday 2027-07-07) at one dealership, with a vehicle that has other appointments but none
  then. Plans from `EXPLAIN (ANALYZE, BUFFERS)` are in `artifacts/verification/T9-02.json` and
  `T9-03.json` (git-ignored); the shape is:

  ```text
  Append  (actual rows=10)
    ->  Bitmap Heap Scan on appointment  (actual rows=10)
          ->  Bitmap Index Scan on appointment_dealership_period_ix  (actual rows=10)
    ->  Index Scan using appointment_vehicle_no_overlap on appointment appointment_1  (actual rows=0)
  ```

- **Estimate vs actual:** the planner expects about 475 rows from the dealership branch and gets
  10. The plan is still the intended one.
- **The replay lookup joins** `service_bay` (283 rows here) and `technician` (340) with Seq Scans
  and hash joins. That is cheap at this size. At 1,000 dealerships (10,000 bays, 12,000
  technicians) the planner should switch to their primary keys, but that isn't tested.
- **Storage (T9-04):**

  | Part | Bytes | Per row |
  |---|---|---|
  | Whole relation (`pg_total_relation_size`) | 1,140,170,752 | **870** |
  | Table, with TOAST (`pg_table_size`) | 325,410,816 | 248 |
  | `appointment_dealership_period_ix` | 181,747,712 | 139 |
  | `appointment_bay_no_overlap` | 180,232,192 | 138 |
  | `appointment_technician_no_overlap` | 180,215,808 | 138 |
  | `appointment_vehicle_no_overlap` | 130,285,568 | 99 |
  | `appointment_idempotency_key_uq` | 100,925,440 | 77 |
  | `appointment_pkey` | 41,353,216 | 32 |

  **Verdict:** within C-11 (1 KB). Indexes are 71% of the space. The four GiST indexes take 513
  of the 870 bytes. The rows were inserted in time order into empty indexes; a table that has
  seen years of inserts at many dealerships at once, with no `VACUUM FULL`, may be larger.
- **Can the tests fail?** One Debug run with two temporary changes to `Sql.cs`, then restored:
  statement 8 in the `OR` form (data-model §11) failed T9-02; a key lookup on
  `lower(idempotency_key)` failed T9-03. T9-04 is a measurement.

### Durability (T9-01)

- Its own `PostgresFixture`, so restarting the server doesn't touch the assembly's shared one. The
  new `PostgresFixture.RestartAsync` stops and starts the container (Testcontainers waits for
  PostgreSQL again) and recomputes the connection strings, because the host port can change.
- **Can it fail?** With `RestartAsync` changed to replace the container instead (a fresh data
  directory), the test failed with `404 APPOINTMENT_NOT_FOUND`. Restored afterwards.
- **Durability settings (found after the review):** Testcontainers starts PostgreSQL with
  `fsync`, `full_page_writes` and `synchronous_commit` **off** (`pg_settings` source: command
  line), for speed. Every other integration test runs that way, which is fine for them, but the
  first version of T9-01 did too, so its commits weren't flushed when the `201` was sent. T9-01 now
  uses `PostgresFixture.WithDurableSettings()`, which turns the three back on as in the Compose
  server (the image defaults, `postgresql.conf.sample`; the repo doesn't change them), and asserts
  `fsync` and `synchronous_commit` are `on` in the app's own session. Without the new fixture
  option the assertion fails (`off`).
- **What it doesn't show:** the stop is graceful, so PostgreSQL writes everything before it
  exits. A crash itself isn't simulated (known limitation L-15).

### Finding F-T9-1: T2-12's password check has two hits

```text
$ git grep -nE "(PASSWORD|Password)=[^$]" -- ':!*.md' ':!.env.example'
tests/Keyloop.Scheduler.Persistence.Tests/AddPersistenceTests.cs:14:        ConnectionString = "Host=db;Database=scheduler;Username=scheduler_app;Password=not-to-be-echoed",
tests/Keyloop.Scheduler.Persistence.Tests/PersistenceOptionsTests.cs:9:    private const string SecretConnectionString = "Host=db;Password=not-to-be-echoed";
```

- Neither is a credential. Each is a marker that two T4 tests use to check that a connection
  string's password is never echoed in an error or log. No server accepts it.
- **Resolved 2026-12-02, by the human's choice:** the two tests now build their connection string
  with `NpgsqlConnectionStringBuilder` and a marker made from a new `Guid` on each run, and assert
  that this marker never appears. The check was not loosened.
- Re-run: the same `git grep` → no hits (exit 1). The 20 tests of the two classes pass. With
  `PersistenceOptions.ToString()` changed to return the connection string, the "never shows the
  connection string" test fails, so the run-time marker still catches a leak.
- No hit in the files T9 adds, `docker-compose.yml`, `deploy/` or `.github/`.

### Finding F-T9-2: T8-15 failed once in `verify.sh`, with a statement PostgreSQL cancelled

- **Seen:** in T9-07's first `verify.sh` run (Release, a busy machine, a Compose stack running),
  T8-15 (`PoolExhaustionTests.Book__NoPooledConnectionWithinTheConnectTimeout__…`) failed at
  `Assert.Equal(2, holders.Length)`: only one booking got `503`.
- **From the server log of that run:** the two queued requests got `500` (pool exhausted) after
  1006 ms, as expected. The first booking waiting for D1's lock got `503` after 2508 ms (lock wait
  2501 ms), as expected. The second got **`500` after 2519 ms**: `57014 canceling statement due to
  user request`, "while locking tuple (0,1) in relation `dealership_booking_lock`", 10 ms after the
  first one's lock timeout. Expected was a second `503` (or F-1's longer wait).
- **Bounded investigation, 2026-12-02 (at the human's request): cause not established.**
  - *Ruled out, from the code:* the lock statement passes no cancellation token
    (`BookingTransaction` uses `CancellationToken.None`), and neither timeout that could cancel it
    was reached (command timeout 6 s, request timeout 15 s in this test). Nothing in `src/`,
    `tests/`, `deploy/` or `scripts/` calls `pg_cancel_backend` or sets `statement_timeout` or
    `transaction_timeout`. The three tests that call `pg_terminate_backend` are in
    `Persistence.Tests`, against another container, and that function gives `57P01`, not `57014`.
  - *Source revision:* PostgreSQL `REL_18_STABLE` as of 2026-12-02; the server was 18.7. Not
    compared with the `REL_18_7` tag.
  - *Ruled out, from the PostgreSQL 18 source:* lock-wait logging as a wider window.
    `log_lock_waits` is off by default (`guc_tables.c`) and the repo doesn't turn it on.
  - *Still possible, consistent with the evidence, not shown:* a race inside PostgreSQL. A lock
    timeout cancels by signalling its own backend, and PostgreSQL reports "lock timeout" only while
    a flag is set (`postinit.c` `LockTimeoutHandler`; `postgres.c` `ProcessInterrupts`). If the
    second waiter's timer fires just after its tuple lock is granted, between the wait loop's last
    interrupt check and the timer being disarmed (`proc.c` `ProcSleep`), the cancel stays pending.
    Re-arming the timer for the next wait, on the transaction (`XactLockTableWait`), clears the flag
    (`timeout.c` `enable_timeout`), and the pending cancel is then reported as "user request".
    The log line fits this: "while locking tuple" is the context of that transaction wait. **It
    fits any other cancel just as well:** the second waiter is in that wait from about 2508 ms, so a
    cancel from anywhere arriving then gives the same message and context. The log line doesn't
    tell the explanations apart. (That 2518 ms is when its first timer was due is an estimate from
    the response times; the server log of that run isn't kept.)
  - *Not reproduced:* a throwaway program (scratchpad only, not in the repo) replayed the pattern
    directly in SQL on a throwaway `postgres:18` (18.7) container: one session holds the row, two
    waiters with `lock_timeout`, the second timer aimed at the moment the first waiter gives up.
    It never sends a cancel. 2,800 trials: 400 idle, 400 with 16 CPU-bound sessions on 8 CPUs,
    2,000 with the timers aligned under the same load. Every timeout was reported as `55P03`;
    no `57014`. The window in the source is a few instructions wide, but a backend preempted
    inside it on a loaded machine gets the timer's signal only when it runs again, so the real
    window can be longer. This doesn't rule the race out. It doesn't confirm it either. The
    program wasn't kept.
  - *Not examined:* whether Npgsql can send a cancel request for a connection from a token that
    an earlier command in the same request used (the reference-data reads before the transaction
    pass the request's token).
- **How often:** 1 failure in 26 runs that we know of during T9: six `verify.sh` runs (the
  failing one, then five passes: T9-07's second run, two by the AI around the first review, the
  second README check's, and the final gate) and 20 runs of T8-15 alone in Release. The passing
  runs are not evidence that it is gone.
- **Owner:** T8 (test) or T4 (Persistence), once the cause is known. **Nothing changed**: no
  retry, no mapping of `57014` to `503`, no change to T8-15. If it is a product behaviour, a booking
  queued behind another can get `500` instead of `503`, which is the same two-wait situation as
  F-1. Known limitation L-16.

## 9. Status of the open assumptions (T9 AC 8)

Every assumption that was still `open` in `docs/design/`, with the AI's proposal, the human's
decision (2026-12-02) and the result behind it. The decisions are applied in the design documents
named in "Where". Assumptions in accepted ADRs aren't listed: an accepted ADR isn't edited
(AGENTS.md §5), and the tests that settle them are named in the plan's V-47 and V-50.

| # | Where | Assumption (short) | Proposed | Decided (human) | Evidence |
|---|---|---|---|---|---|
| P-1 | data-model, Assumptions | The 3000 ms lock timeout fits a 50-request burst (relies on C-18) | confirmed | **confirmed under the tested burst conditions**, with the F-1 qualification | Largest lock wait in any burst: 106 ms in Release, 524 ms in Debug (section 3). Holds only while holders let go quickly; a stuck lock is F-1 (L-10) |
| P-2 | data-model | Npgsql's `Timeout` bounds the wait for a pooled connection | confirmed | **confirmed under the tested configuration and conditions** | T8-15: with `Timeout` 1 s, queued requests failed after 1013–1078 ms (section 4, DM-1 input) |
| P-3 | data-model | The API image has IANA time-zone data | confirmed | **confirmed** | T9-05: the API started under Compose, so its start-up zone check passed, and booked at a `Europe/London` dealership |
| P-4 | data-model | Storage per appointment stays near C-11's 1 KB with six indexes | confirmed | **confirmed** | T9-04: 870 bytes per row at 1.31 M rows (section 8) |
| P-5a | data-model | The API accepts only a UUID as the key; a key reused with a different request gets `422` | confirmed, for the format | **confirmed** | The key-form cases of V-36 (T6); `Replay__SameKeyOtherVehicle__KeyReused`; T8's same key at two dealerships at once (one `201`, one `422 IDEMPOTENCY_KEY_REUSED`) |
| P-5b | data-model | Clients generate globally unique keys | (part of P-5) | **stays open** | Can't be tested here: the API can't see how a client makes its UUIDs. The UUID check and the request fingerprint are not evidence that customers are isolated from each other, and no such isolation is claimed |
| P-6 | api-contract | Bursts clear within about 1 s, so `Retry-After: 1` is sensible | confirmed | **confirmed for the tested workload**. `Retry-After` is a recommendation, not a guarantee of recovery time | Every burst cleared in under 1 s, worst 596 ms (section 3, V-46) |
| P-7 | architecture | One deployable and one datastore are enough; datastore capacity to confirm by load test | stays open | **stays open** | No load test at the peak rates of capacity §2.2 was run. T8 measured bursts and sequential latency only. Known limitation L-2 |
| P-8 | architecture | No cloud hosting target; runs locally or in CI through containers | confirmed | **confirmed** | T9-05 (clean clone under Compose) and the Verify .NET CI job on every PR |
| P-9 | capacity C-11 | 1 KB stored per appointment, indexes included | confirmed | **confirmed** | As P-4 |
| P-10 | capacity C-18 | A turn takes 5–20 ms | confirmed, as an upper bound | **confirmed as a conservative capacity-planning estimate under the tested conditions, not as a guaranteed upper bound.** The 5–20 ms estimate is kept | Measured 0.6–3.8 ms per turn in Release and 10.7–11.9 ms in the slowest Debug burst (section 3), on a busy laptop with the API in process |
| P-11 | capacity C-1 to C-10, C-13, C-14, C-17. **Since 2026-12-03, C-13 is confirmed** at 6 months by the human and enforced by requirements A-12 (section 11) | Network size, opening hours, durations, utilisation, attempts, reads, traffic window, peak factor, horizon, customers, attempts on a full day | stay open | **stay open** | Business inputs. No test can confirm them; they need a real customer's figures |

## 10. Assumptions, risks and verification (T9 report)

### Assumptions
- The volume data's density per dealership, not the 46.8 M-row full table, is what decides the
  plans of statements 8 and 1 — status: open (the full table wasn't built; L-17)
- A graceful PostgreSQL restart on a server with `fsync` and `synchronous_commit` on is enough
  evidence for NFR-2 — status: open (a crash isn't simulated; L-15)
- T8's interim results stand as the final T8 evidence — status: confirmed (human, 2026-12-02)
- Assumptions inside accepted ADRs need no T9 proposal, because accepted ADRs aren't edited —
  status: confirmed (human, 2026-12-02: "Accepted ADRs should remain unchanged")
- PostgreSQL `REL_18_STABLE` matches 18.7 in the functions F-T9-2 cites — status: open (not
  compared with the `REL_18_7` tag)

### Risks
- **Plans at full scale (L-17):** low likelihood, medium impact. At 1,000 dealerships the replay
  lookup's joins to `service_bay` and `technician` should use their primary keys, but only 28
  dealerships were loaded. Mitigation: repeat T9-02 to T9-04 with the full reference data, then at
  full row count, before production use.
- **Durability beyond a clean restart (L-15):** low likelihood with the image defaults, high impact
  if a crash loses a confirmed booking. Mitigation: a crash test (immediate stop, restart, read).
- **Storage growth:** low impact. 870 bytes per row measured on freshly inserted data; years of
  inserts may bloat the GiST indexes. Mitigation: measure on real data; purge is L-7.
- **T8 gaps carried into the hand-off:** medium likelihood that T8-01 doesn't exercise contention,
  low impact because T8-02 does (section 6). Listed as L-14.
- **Unexplained cancel in T8-15 (F-T9-2):** low likelihood (1 in 26 known runs), medium impact: a
  PR gate fails now and then, and if the product can cause it, a waiting booking gets `500`
  instead of `503`. A bounded investigation didn't establish the cause (section 8). Mitigation:
  investigate under T8/T4, starting with the unexamined Npgsql path; a failed gate with `57014` in
  T8-15's log is this finding, and a passing re-run doesn't show it is fixed.
- **Password check (F-T9-1):** resolved; the markers are generated at run time and the check has
  no hits.

### Verification
- Ran: `./scripts/verify.sh` on `phase5-t9-hand-off` (Release) → exit 0 every time the AI ran it:
  565 tests, 562 passed, 0 failed, 3 skipped (the explicit Volume tests); `pins OK: 8 pinned`;
  `openapi.json is current`; `ALL CHECKS PASSED`. Three runs: before the first review, after its
  fixes, and at the end, on the F-T9-1 change (format check included). T9-01 runs in it.
- Ran (fresh subagents): `verify.sh` in the two README checks → three runs: the first failed on
  T8-15 (F-T9-2), the other two passed with the same counts.
- Ran: `dotnet test --project tests/Keyloop.Scheduler.Persistence.Tests --filter-trait
  "Category=Volume" --explicit only` → 3 passed, three times (Debug; load 127, 103 and 103 s; the
  last after the review's `SET TIME ZONE 'UTC'`, with the same 870 bytes per row). Without
  `--explicit only`: 3 skipped, no data loaded (5 s).
- Ran: T9-01 with the durable-settings assertion on the old fixture → failed (`off`); with
  `WithDurableSettings()` → passed.
- Ran: the T9-01, T9-02 and T9-03 mutations (section 8) → each failed its test; restored, then
  passed again.
- Ran: `./scripts/clean-clone-check.sh` with no settings → `booking: 201`, exit 0, twice: inside a
  throwaway `docker:dind` container from an empty build cache (44 s), and on the host once 8080
  was free (9 s). Earlier, `CLEAN_CLONE_API_PORT=18080` and `=018080` → the same. Nothing of any
  run's project was left in Docker; the `docker:dind` container and its volume were removed.
- Ran: `./scripts/check-startup-exit.sh` from a throwaway clone → `STARTUP EXIT CHECK PASSED`,
  linux/arm64.
- Ran: `git grep -nE "(PASSWORD|Password)=[^$]" -- ':!*.md' ':!.env.example'` → 2 hits before the
  F-T9-1 fix; none after (exit 1). `dotnet test --project tests/Keyloop.Scheduler.Persistence.Tests
  --filter-class "*PersistenceOptionsTests" --filter-class "*AddPersistenceTests"` → 20 passed;
  with `PersistenceOptions.ToString()` returning the connection string → 1 failed, then restored.
- Ran: T8-15 alone 20 times in Release → 20 passed. The F-T9-2 reproduction program (scratchpad,
  not kept) → 2,800 trials, no `57014`.
- Not verified: the volume tests in Release, with 1,000 dealerships' reference data or at 46.8 M
  rows (L-17); crash recovery (L-15); the clean clone on linux/amd64; the README as edited after
  the second check wasn't followed a third time; the cause of F-T9-2, including the Npgsql path.

## 11. Booking horizon (2026-12-03)

Requirements A-12: a booking may start at most 6 calendar months (UTC) after the current time;
later starts get `422 BOOKING_REJECTED` with `START_TOO_FAR_AHEAD` (contract §2.3). Apple M3,
Docker Desktop, .NET SDK from `global.json`, Debug.

| Test | What it shows | Result |
|---|---|---|
| `BookingRulesTests`: exactly 6 months ahead; +1 minute; +1 second | The boundary is inclusive, to the second | Pass |
| `BookingRulesTests`: 31 Aug 2026 → 28 Feb 2027, 31 Aug 2027 → 29 Feb 2028 (accepted), 1 March (rejected) | Month ends clamp to the shorter month's last day; leap year | Pass |
| `BookingRulesTests`: clock at `-01:00` | Months are counted in UTC, not in the clock's offset | Pass |
| `BookingRulesTests`: not owned + too far ahead + outside hours | Catalogue order with the new code | Pass |
| `ReasonCodesTests`: `START_TOO_FAR_AHEAD` | Contract spelling | Pass |
| `AcceptanceTests`: AC-14 | `201` at exactly 6 months; `422 [START_TOO_FAR_AHEAD, startAt]` and its `detail` one minute later | Pass |
| `AcceptanceTests`: replay with the start beyond the horizon | A replay skips stage 3 | Pass |
| Year-9999 tests (Domain, Application, API) | Now report `START_TOO_FAR_AHEAD` as well as opening hours; still `422`, never `500` | Pass |
| Postman AC-14, 30 weeks ahead | The rule on the real stack | Pass |

- Ran: `./scripts/verify.sh` → `ALL CHECKS PASSED`; tests total 577, succeeded 574, failed 0,
  skipped 3 (the opt-in volume tests); `openapi.json is current` (it lists no reason codes).
- Ran: `BASE_URL=http://localhost:18080 ./scripts/api-smoke.sh` against a separate Compose project
  with a new volume → 89 requests, 104 assertions, 0 failed. A second run on the same database →
  49 of 104 assertions failed, as [`tests/api/README.md`](../../tests/api/README.md) and
  ADR 0012 say. The project, its volume and images were then removed.
- Ran: the README's `DAY`, `KEY`, booking, replay and overlap commands against that stack →
  `201`, `201` with the same `id`, `409 [VEHICLE_ALREADY_BOOKED]`. The `DAY` line in `zsh -f -i`
  (macOS's default interactive shell) → `2026-12-07`; in `debian:stable-slim` with GNU `date` →
  `2026-12-07`.
- Ran: `CLEAN_CLONE_API_PORT=18080 ./scripts/clean-clone-check.sh` on commit `b77f472` (8080 was
  taken on the host) → `booking: 201` for `2026-12-07T09:00:00Z`, `CLEAN CLONE CHECK PASSED`; the
  stack was removed.
- Not verified: the volume tests at the 6-month hot set (known limitation L-17); the README
  commands and `clean-clone-check.sh` on an actual Monday. After the review, the Postman
  pre-request comments changed (comments only) and the collection wasn't re-run.
