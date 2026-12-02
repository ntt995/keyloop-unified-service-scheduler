# Test results: system verification (T8)

- **Date:** 2026-11-30. **Updated:** 2026-12-02, with the results after the BUG-1 fix.
- **Status:** interim. T8 isn't done. T8-04 failed on the product code at the time
  ([BUG-1](#bug-1-a-same-vehicle-race-can-answer-500)). It is fixed under ADR 0011 (PR #12). The
  tables below are the runs before the fix; the results after it are under BUG-1.
- **Scope:** [`T8-system-verification.md`](../plan/T8-system-verification.md), T8-01 to T8-16.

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
- **Decision needed:** at least require 2 × lock timeout < command timeout at start-up and correct
  the wording; or also bound the whole statement (e.g. `statement_timeout`). Either changes
  accepted concurrency rules.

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
2. Decide F-1 and DM-1.
3. Make T8-01 reliably contend (for example, fill the pool first), and repeat M1.
4. `scripts/verify.sh` exit 0, the `project-code-review` pass, the collaboration-log entry, and the
   T8 commit.
5. Repeat T8-14 on an idle machine.
