# 0005. Concurrency control: per-dealership lock in the booking transaction, with exclusion constraints as a backstop

- **Status:** Accepted (2026-11-28)
- **Date:** 2026-11-28
- **Related:** FR-3, FR-4, NFR-1, NFR-4, AC-7, AC-9; capacity §2.3 (bursts, C-16 to C-18), R-2, R-7;
  ADR 0001, 0004; [`architecture.md`](../design/architecture.md) §3.3, §5

## Context

Two requests that check availability and then insert can both see a free bay and both insert:
the classic check-then-insert race (R-2). NFR-1 allows **zero** double bookings of a bay,
technician (both within one dealership, I-4) or vehicle (which can be booked at any dealership).

From the capacity estimate:
- Contention exists only **within one dealership** for bays and technicians.
- Average contention is low (~38 attempts/hour per dealership at peak), but a **burst of 50
  simultaneous requests for one slot** must be handled (C-16, AC-7).
- If competing requests take turns, the k-th waits about k × T, where T is the time per turn
  (C-18, assumed 5–20 ms, not measured).
- A mechanism that detects conflicts coarsely and retries the losers can cost up to
  50 × 51 ÷ 2 = 1,275 checks for one burst.

The allocation rule is deterministic (A-4), so in a burst every request computes **the same**
"first free" bay and technician. Any optimistic scheme therefore makes them all collide on the
same rows.

Datastore facts (PostgreSQL, ADR 0004), checked on 2026-11-28: `SELECT … FOR UPDATE` locks rows
until the transaction ends; transaction-level advisory locks are released automatically at
transaction end; exclusion constraints raise SQLSTATE `23P01`. Sources:
<https://www.postgresql.org/docs/current/explicit-locking.html>,
<https://www.postgresql.org/docs/current/errcodes-appendix.html>.

Snapshot rules that decide **what a request sees after it waits for the lock**, from
<https://www.postgresql.org/docs/current/transaction-iso.html> (§13.2.1–13.2.2), checked 2026-11-28:
- Read Committed is the default. Under it, "a `SELECT` query sees a snapshot of the database as of
  the instant the query begins to run", so successive statements in one transaction can see
  different data.
- When a locking statement waits and then proceeds, PostgreSQL re-checks the updated version of
  the *locked row*, but the statement "does not see effects of those commands on other rows in the
  database". Other rows read by the same statement come from the snapshot taken before the wait.
- Under Repeatable Read, every statement uses the snapshot from the transaction's first
  statement. A serialisation error is raised only if the other transaction "actually updated or
  deleted the row, not just locked it".

## Options considered

### Option A — Per-dealership lock, then check and insert, in one transaction; exclusion constraints as backstop
Each booking transaction first locks its dealership (e.g. `SELECT … FOR UPDATE` on the dealership
row), then reads overlapping appointments, picks a bay and technician, inserts and commits.
Exclusion constraints on (bay, interval), (technician, interval) and (vehicle, interval),
limited to confirmed appointments, reject any overlap that gets past the lock.
- Pros: bookings for one dealership take turns, so there are no retry loops and losers are
  rejected with the correct reason on their turn; different dealerships never block each
  other; the datastore guarantees the invariants even if the code has a bug; the constraint also
  covers the one case the lock doesn't: the same vehicle booked at two dealerships at once.
- Cons: in a burst, requests queue (k × T wait); two mechanisms to understand; the lock must be
  taken first, in every booking path, or the backstop turns into the main mechanism.

### Option B — Exclusion constraints only (optimistic insert)
Check without a lock, insert, and if the insert fails with `23P01`, retry with the next
candidate or re-check.
- Pros: one mechanism, enforced by the datastore; no waiting when there's no conflict.
- Cons: with the deterministic pick (A-4), all 50 burst requests try the same bay and
  technician, and all but one fail; each retry collides again. That leads to the retry
  multiplication in capacity §2.3 (up to ~1,275 attempts). Finding which constraint failed and
  re-planning adds code.

### Option C — SERIALIZABLE isolation with retry on serialisation failure
- Pros: the datastore detects any anomaly; no explicit locks.
- Cons: same retry multiplication as B under bursts; serialisation failures can also hit
  unrelated transactions (false positives); every booking path needs a correct retry loop.

### Option D — In-process lock per dealership (in application memory)
- Pros: simple; no database lock.
- Cons: only works with exactly one app instance; breaks the NFR-5 scale-out property and is
  silently wrong as soon as a second instance runs. Rejected.

## Comparison

| Criterion | A: Dealership lock + constraints | B: Constraints only | C: Serializable + retry | D: In-process lock |
|---|---|---|---|---|
| NFR-1 zero double bookings | Yes (lock + datastore guarantee) | Yes (datastore guarantee) | Yes | Only with one instance |
| Burst of 50 (C-16): extra work | None; 50 turns | Up to ~1,275 attempts | Similar to B | None |
| Burst latency | k × T (bounded by lock timeout) | Retries add up; unpredictable | Retries; unpredictable | k × T |
| Cross-dealership vehicle conflict | Caught by constraint | Caught | Caught | Not caught across instances |
| Different dealerships block each other | No | No | Possible false conflicts | No |
| Complexity | Medium | Medium (retry logic) | Medium (retry logic) | Low, but wrong at scale |

## Decision

We choose **Option A**: lock the dealership at the start of each booking transaction, then check,
pick and insert, with exclusion constraints on bay, technician and vehicle intervals (confirmed
appointments only) as a backstop. A `23P01` on the vehicle constraint is reported as
`VEHICLE_ALREADY_BOOKED` (the cross-dealership case). A `23P01` on the bay or technician
constraints means the **lock protocol below was broken**: the lock was skipped, the isolation
level was wrong, or the lock was combined with a read. That is a bug: it is logged as an error,
and the request is rejected, not retried silently. A unique-key violation on the idempotency key
is a different, expected case: the same key used at another dealership, reported as the
key-reuse error (`architecture.md` §3.1, booking order item 7).

B and C are correct but turn the burst case into retry storms, because the deterministic pick
makes every request aim at the same resources. D is wrong as soon as there are two instances.

### Lock protocol (required for correctness)

The design works only if a request that waited for the lock then **reads the previous holder's
committed appointment**. Every booking transaction must therefore follow these rules:

1. **Isolation: Read Committed, set explicitly** when the transaction begins. Don't rely on the
   server or driver default, which can be changed.
2. **The lock is its own statement.** It locks the dealership and reads nothing else. It is never
   combined with the idempotency lookup or the availability query (no join, sub-query or CTE
   with the lock).
3. **Reads that depend on other bookings come after the lock**, as separate statements: the
   under-lock idempotency check, then the overlapping-appointments query, then the insert. Each
   starts after the wait, so it sees everything committed before the lock was granted. The
   replay lookup that runs before validation needs no lock, because it only returns results
   that are already committed. The full order, including where replay and the time-sensitive
   rules go, is defined once in [`architecture.md`](../design/architecture.md) §3.1.
4. **Reads of reference data may come before the lock**, because reference data doesn't change at
   runtime (A-10). This keeps the lock held only for the check and the insert.

Why each rule matters:
- If the lock and the availability read are one statement, the read uses the snapshot from
  before the wait. The loser then picks the bay the winner just took, and the insert fails with
  `23P01`, even though the code took the lock.
- Under Repeatable Read, the whole transaction keeps its first snapshot. The winner only *locks*
  the dealership row and doesn't update it, so no serialisation error is raised, the loser reads
  stale data, and it gets the same `23P01`. Serializable also uses a single snapshot, so it breaks
  the design too (the exact error it raises was not checked). **Raising the isolation level "for
  safety" silently breaks this design.**

Lock waiting is bounded by a lock timeout, after which the caller gets a "busy, retry later"
response. The exact lock statement and timeout value are set in Phase 3, within these rules.

## Consequences

- Positive: predictable behaviour in a burst (a queue, not a storm); correct reasons on
  rejection; the invariant also holds at the datastore level.
- Negative / accepted downsides: requests at the back of a 50-request burst wait about 50 × T.
  At T ≥ 10 ms that reaches the 500 ms target (capacity R-7). Accepted for now: bursts are rare,
  and lock-wait time is logged so the Phase 4 burst test measures T.
- Negative / accepted downsides: correctness depends on a protocol (isolation level and
  statement order) that the type system can't enforce. Mitigated by the tests below, and by
  keeping the whole booking transaction in one place in the code.
- Cost and difficulty of reversing: low to medium. The lock is one statement in the booking
  transaction; the constraints are schema. Switching to B means removing the lock and adding
  retry logic.
- Follow-ups: Phase 3 sets the lock statement, the lock timeout, the constraint definitions and
  the mapping of `23P01` per constraint. The Phase 3 data-access ADR must show how the chosen
  library sets Read Committed explicitly and sends the lock as a separate command. Add the lock
  protocol to the `project-code-review` checks for the booking transaction (skill change, needs
  approval). If the burst test shows T too high, revisit with a new
  ADR (e.g. a finer lock per resource, or a non-deterministic pick to spread requests).

## Verification

- AC-7: 50 parallel requests for the last bay and technician → exactly one `Confirmed`, 49
  rejected with an availability reason, no overlapping rows; burst latency and lock-wait times
  recorded.
- Parallel requests for **different** dealerships don't wait on each other (test asserts
  lock-wait time ≈ 0).
- Same vehicle booked at two dealerships in parallel → one confirmed, one
  `VEHICLE_ALREADY_BOOKED` (AC-9 variant).
- Backstop test: inserting an overlapping appointment directly, bypassing the lock → `23P01`.
- Lock-protocol test (deterministic, two transactions): T1 takes the lock and inserts the last
  free slot; T2 starts and waits on the lock; T1 commits; T2 must reject with an availability
  reason (`NO_BAY_AVAILABLE` / `NO_QUALIFIED_TECHNICIAN_AVAILABLE`), **not** `23P01`. The same test
  run under Repeatable Read is expected to fail with `23P01`; that run documents why rule 1
  exists.
- AC-7 also detects a broken protocol: any loser that gets an error instead of an availability
  reason fails the test.
