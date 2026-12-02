# 0011. A deadlock on the appointment insert is handled as a vehicle conflict

- **Status:** Accepted (by the human, 2026-12-02)
- **Date:** 2026-11-30
- **Related:** NFR-1, NFR-3, NFR-4, AC-9; ADR
  [0005](0005-concurrency-per-dealership-lock-plus-exclusion-constraints.md),
  [0007](0007-data-access-dapper-dbup-migration-job.md) rule 4 (this ADR adds to its mapping);
  [`data-model.md`](../design/data-model.md) §5–6, §10.2;
  [BUG-1](../verification/test-results.md#bug-1-a-same-vehicle-race-can-answer-500)

## Context

The human chose Option A on 2026-11-30, as the AI recommended, and accepted this ADR on
2026-12-02. It records that choice and what was found while writing it.

Bookings for one vehicle at two dealerships take different dealership locks. Only the vehicle
exclusion constraint stops them overlapping (ADR 0005). The AC-9 variant of ADR 0005 promises the
loser `VEHICLE_ALREADY_BOOKED`. ADR 0007 rule 4 delivers that for `23P01`, the exclusion
violation.

The loser can get a deadlock instead (`40P01`). `InsertErrorMapper` has no case for it, so the
caller gets `500`. T8-04 found this: 8 of 400 rounds in 20 Debug runs. No round stored two rows,
so NFR-1 holds.

Facts, checked on 2026-11-30:
- An exclusion constraint is checked after the row is in the index. If two transactions both
  insert and then check, each finds the other's uncommitted row and waits. PostgreSQL's source
  says: "The deadlock detector will detect that, and abort one of the transactions"
  ([`execIndexing.c`](https://github.com/postgres/postgres/blob/REL_18_STABLE/src/backend/executor/execIndexing.c)).
- Which transaction is aborted "is difficult to predict and should not be relied upon"
  ([§13.3.4](https://www.postgresql.org/docs/18/explicit-locking.html)).
- The deadlock check runs after `deadlock_timeout`, 1 s by default
  ([Lock Management](https://www.postgresql.org/docs/18/runtime-config-locks.html)).
- The `40P01` error names no constraint.
- A unique index checks while it inserts. Indexes are filled in OID order
  ([`relcache.c`](https://github.com/postgres/postgres/blob/REL_18_STABLE/src/backend/utils/cache/relcache.c),
  `RelationGetIndexList`). On PostgreSQL 18.7 with `0001_schema.sql`, the order is: primary key,
  `appointment_idempotency_key_uq`, then the bay, technician and vehicle exclusion constraints.

**Where this differs from `23P01`.** A `23P01` is raised after the other booking has committed.
A `40P01` isn't: the other transaction was waiting for the aborted one, so it resumes only now.
**It normally hasn't committed when the loser is answered, and it can still fail.** So ADR 0007's
reason why the second key lookup sees the winner doesn't apply here. The same holds for any option
that answers straight after the deadlock.

**Which cycles can happen.** Bays and technicians belong to one dealership, and its lock makes
those inserts take turns. So under the lock protocol, two bookings can only wait for each other
over the vehicle. Two bookings with the **same idempotency key** aren't expected to deadlock: the
second one waits at the unique index, before it has anything in an exclusion index that the first
could find. This is reasoning from the index order above, not a reproduced test.

## Options considered

### Option A — Treat `40P01` from the insert like the vehicle `23P01`
Roll back, look the key up again, and answer from what is stored. With nothing stored, answer
`409 VEHICLE_ALREADY_BOOKED`.
- Pros: smallest change. Keeps the contract. Reuses the rule 4 path. No retry, no new lock.
- Cons: the cause is **inferred**, because the error names no constraint. A deadlock caused by a
  broken lock protocol would also be reported as a vehicle conflict. The `409` is given before the
  other booking commits, so it is wrong if that booking then fails.

### Option B — Map `40P01` to `503 BUSY`
- Pros: claims nothing about the cause or the other booking. A retry with the same key is
  evaluated again and gets the real answer.
- Cons: the loser of the AC-9 race no longer gets `409` first time. "Busy" also stops meaning only
  that the lock wait ran out.

### Option C — Also lock the vehicle, after the dealership
For example with a transaction-level advisory lock on the vehicle.
- Pros: removes this cycle. The loser then sees the committed row in statement 8, so the answer
  is verified.
- Cons: changes the ADR 0005 lock protocol, so it needs a superseding ADR. While a booking waits
  for the vehicle lock it still holds its dealership lock, so that dealership's queue waits too.
  Different dealerships can then delay each other.

### Option D — Retry the transaction once
PostgreSQL's docs name retrying as a way to handle deadlocks that can't be avoided.
- Pros: the loser is evaluated against what is really there.
- Cons: contradicts ADR 0007 rule 3 (no automatic retry). The retried insert can wait or deadlock
  again, so it needs its own limit, and it lengthens a request that has already waited 1 s.

## Comparison

| Criterion | A: As vehicle conflict | B: Busy | C: Vehicle lock | D: Retry once |
|---|---|---|---|---|
| NFR-1 no double booking | Holds | Holds | Holds | Holds |
| AC-9 variant: `409` on the first try | Yes | No | Yes | Usually |
| Answer verified against a committed row | No | No claim made | Yes | Yes, if the retry completes |
| NFR-3 idempotency | Holds (see Decision) | Holds | Holds | Holds |
| Dealerships stay independent | Yes | Yes | No, for this race | Yes |
| Added delay for the loser | About 1 s | About 1 s | None from deadlocks | About 1 s or more |
| Change to accepted ADRs | Adds a mapping row | Adds a mapping row | Changes the lock protocol | Reverses rule 3 |

## Decision

We choose **Option A**. It keeps the promised answer with the smallest change. When the answer is
wrong, nothing is stored for it, so a retry is evaluated again (NFR-3, `architecture.md` §3.4).
B is the safer claim but gives up the `409`. C verifies the answer, but it changes the lock
protocol and couples dealerships for a rare race. D reverses a rule that keeps the booking path
predictable.

This ADR **adds to** ADR 0007 rule 4 and supersedes nothing. ADR 0007 is not edited.

Rules:
1. **Only the insert.** The mapping applies to a `40P01` raised by statement 9. The exclusion
   constraints aren't deferrable, so they are checked there. A `40P01` from any other statement
   stays unexpected: logged as an error, generic server error.
2. **Same path as the vehicle `23P01`:** roll back explicitly, then look the key up again outside
   the failed transaction. Stored with the same fingerprint → replay. Stored with a different one
   → key reuse. Not stored → `VEHICLE_ALREADY_BOOKED`. If the lookup fails, the error is rethrown,
   as today.
3. **Key precedence rests on the index order.** The lookup can't be relied on to see the other
   booking, because that booking may not have committed. ADR 0007's rule that key outcomes win
   still holds because same-key bookings aren't expected to deadlock (Context). That depends on
   `appointment_idempotency_key_uq` being checked before the exclusion constraints, so a test must
   pin that order.
4. **Always logged.** Each mapped deadlock logs a warning with its own event name, the dealership
   ID and the SQLSTATE, so an inferred answer can be found and counted.
5. **No retry** (ADR 0007 rule 3 is unchanged).

## Consequences

- Positive: this race answers `409 VEHICLE_ALREADY_BOOKED`, as the contract says, not `500`. No
  schema, lock or contract change.
- Negative / accepted downsides:
  - **The answer is inferred.** If the other booking then fails, or the deadlock had another
    cause, the caller is told the vehicle is booked when it may not be. A retry gets the real
    answer, but a client has no way to know it should retry.
  - **A broken lock protocol can look like a vehicle conflict.** A bay or technician `23P01` is
    still reported as a bug, but a deadlock between two same-dealership inserts wouldn't be.
    Tests only partly cover this. The AC-7 burst tests use 50 vehicles and fail on a
    `VEHICLE_ALREADY_BOOKED` answer, but they catch a broken lock only if the race happens: with the
    lock removed, T8-01 passed in its one run, while T8-02 failed
    ([mutation checks](../verification/test-results.md#6-can-the-tests-fail-mutation-checks)).
    These tests aren't committed yet. ADR 0005's two-transaction lock-protocol test (V-10) is
    the deterministic check. In production, only the warning of rule 4 shows it.
  - **The loser waits about `deadlock_timeout`** (1 s by default), over the NFR-4 booking target
    of 500 ms (p95). Accepted: it needs two simultaneous requests for one vehicle.
  - **With a short `lock_timeout` the answer is `503 BUSY` instead.** If the lock timeout runs
    out before the deadlock check, the waiter gets `55P03`. Observed with 500 ms against the 1 s
    default. The shipped 3000 ms is longer. No start-up check is added, because `503` is a
    correct, retryable answer.
- Cost and difficulty of reversing: low. It is one mapping row. Moving to B, C or D later needs a
  new ADR.
- Follow-ups, after acceptance:
  - Fix BUG-1 as a T4 change, then re-run T8.
  - Add the `40P01` row to [`data-model.md`](../design/data-model.md) §6,
    [`architecture.md`](../design/architecture.md) §3.2 and
    [`api-contract.md`](../design/api-contract.md) §4, and the new `InsertErrorKind` member to
    [`code-layout.md`](../design/code-layout.md). These are approved documents, so the human
    approves the edits.
  - Log the decision in [`ai-collaboration.md`](../ai-collaboration.md).

This ADR doesn't decide finding F-1 (the lock timeout applies to each lock wait) or DM-1 (pool
timeout).

## Verification

- `BookingDeadlockTests` forces the cycle and passes. It also shows that the loser is answered
  while the other transaction is still open.
- Mapping tests for `40P01` from the insert: key stored with the same fingerprint → replay;
  different fingerprint → key reuse; not stored → `VEHICLE_ALREADY_BOOKED`.
- A `40P01` from any other statement stays unexpected.
- The warning of rule 4 is logged.
- A schema test asserts that `appointment_idempotency_key_uq` comes before the three exclusion
  constraints in OID order. T8-05 (same key at two dealerships) still gives one `201` and one
  `422`.
- T8-04 gives no `500` in 20 Debug runs. Before the fix, 7 of 20 runs failed. Because the race is
  intermittent, `BookingDeadlockTests` is the main proof.

---

### Assumptions
- Same-key bookings can't deadlock, because the unique index is checked before the exclusion
  constraints — status: open (follows from the source and the observed order; no test forces it)
- A rare `409` that a retry would turn into `201` is acceptable to callers — status: open
  (confirmed if this ADR is accepted)

### Risks
- **A later migration rebuilds `appointment_idempotency_key_uq`**, giving it a higher OID than the
  exclusion constraints — low likelihood, medium impact (a key reuse could be reported as a
  vehicle conflict). Mitigation: the schema test above.
- **A new deadlock source appears** (a new constraint, lock or write path) and is reported as a
  vehicle conflict — low likelihood, medium impact. Mitigation: rule 1, the warning of rule 4,
  and review of any change to the booking transaction.

### Verification
- Ran: `dotnet test --project tests/Keyloop.Scheduler.Persistence.Tests --filter-class
  "*BookingDeadlockTests"` at `3396772` plus the uncommitted T8 work → 1 failed of 1, with `40P01:
  deadlock detected`. This is expected before the fix.
- Ran: a throwaway `postgres:18` container (18.7) with `0001_schema.sql` → `deadlock_timeout` 1 s;
  the index order stated in Context. Two sessions on a scratch exclusion constraint: the first
  waiter got `40P01` with `lock_timeout` 3000 ms and `55P03` with 500 ms.
- Read the PostgreSQL 18 pages and `REL_18_STABLE` source files linked above, through a fetch
  subagent.
- Not run: nothing here is implemented, so none of the tests under Verification passes yet. The
  T8-04 failure counts come from the T8 results and weren't re-run.
