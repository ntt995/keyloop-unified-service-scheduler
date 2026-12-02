# T4 — Persistence: SQL and the booking transaction

- **Status:** Blocked on T2, T3 · **Depends on:** T2 (fixture, schema), T3 (Domain types,
  `Allocation.Pick`) · **Touches:** `src/Keyloop.Scheduler.Application` (ports and DTOs only),
  `src/Keyloop.Scheduler.Persistence`, `tests/Keyloop.Scheduler.Persistence.Tests`,
  `tests/Keyloop.Scheduler.TestSupport` (`PgActivity`)
- **Design refs:** ADR [0005](../adr/0005-concurrency-per-dealership-lock-plus-exclusion-constraints.md)
  (lock protocol), ADR [0007](../adr/0007-data-access-dapper-dbup-migration-job.md) rules 1–7;
  [`data-model.md`](../design/data-model.md) §5, §6, §10; [`architecture.md`](../design/architecture.md)
  §3.1 items 4–7; [`code-layout.md`](../design/code-layout.md) §3.2 (ports), §3.3, §4

## Goal and why

This is where double-booking is prevented (NFR-1, R-2). The booking transaction has to run
statements 4–10 in exactly the order ADR 0005 and data-model §5 give, and map every database error
the way ADR 0007 rule 4 says. Layer by layer, this ticket has to **prove that against real
PostgreSQL by itself**, with no HTTP: two-session tests coordinated on real lock waits.

## Scope

**In:**
- The Application port interfaces and DTOs (code-layout §3.2, types only, no `BookingService`).
- `PersistenceOptions` with validation, and `AddPersistence`.
- `AppointmentReader`, `ReferenceDataReader`, `BookingTransaction`, `InsertErrorMapper`, `Sql`.
- The exceptions.
- `PgActivity` in TestSupport.

**Out:** booking order before the lock (T5), HTTP mapping (T6), parallel bursts (T8).

## Implementation notes

**SQL** (all in `Sql`, parameterised, with ranges built in SQL as ADR 0007 rule 6 requires):
- `FindByKey` / `GetById`: `appointment` joined to `service_bay`, `technician` and `service_type`,
  returning the `AppointmentView` columns. `FindByKey` also returns `request_fingerprint`.
- `LoadReferenceData`: one round trip of four scalar sub-selects (customer exists, vehicle exists,
  vehicle owned by the customer, service type row, dealership row), or several small queries. The
  implementer chooses, but nothing is concatenated.
- `OpeningHoursForDay`: by `(dealership_id, iso_day_of_week)`.
- `Bays`, `QualifiedTechnicians` (statement 3).
- `LockDealership`: `SELECT 1 FROM dealership_booking_lock WHERE dealership_id = @DealershipId FOR UPDATE`.
- `Overlapping` (statement 8): the dealership branch `UNION ALL` the vehicle branch, both filtered
  on `status = 'Confirmed'` and `tstzrange(start_at, end_at, '[)') && tstzrange(@StartUtc, @EndUtc, '[)')`.
- `InsertAppointment`: every column, with `status = 'Confirmed'`.

**`BookingTransaction.ExecuteAsync`.** This is the one algorithm the order of which must not be
left to judgment (ADR 0005, ADR 0007 rules 1–3, 2b, 4; data-model §5–6):

```text
open connection from NpgsqlDataSource            (CancellationToken.None, contract §4)
await using conn; await using tx = BeginTransactionAsync(IsolationLevel.ReadCommitted)
try
  ExecuteAsync(Sql.SetLockTimeout(options.LockTimeoutMs), tx)                           -- st. 5
  stopwatch.Start
  QuerySingleAsync<int>(Sql.LockDealership, tx)    -- st. 6; zero rows → InvalidOperationException
  lockWait = stopwatch.Elapsed
  stored = FindByKey(tx)                                                                -- st. 7
  if stored: RollbackAsync; return stored.Fingerprint == request.Fingerprint ? Replayed : KeyReused
  busy = Query<BusyAppointment>(Sql.Overlapping, tx)                                    -- st. 8
  pick = Allocation.Pick(request.Resources.Bays, request.Resources.QualifiedTechnicians, busy, vehicleId)
  if NotAvailable: RollbackAsync; return Unavailable(reasons, lockWait)
  ExecuteAsync(Sql.InsertAppointment, tx)                                               -- st. 9
  CommitAsync                                                                           -- st. 10
  return Confirmed(view built from request + pick, lockWait)
catch InvalidOperationException from st. 6:
  RollbackAsync; log Error {DealershipId}; throw LockRowMissingException
catch PostgresException e:
  RollbackAsync (a rollback failure gets its own entry, naming e; it never replaces e)
  kind = InsertErrorMapper.Classify(e)
  LockTimeout            → log Warning; return Busy(lockWait so far)
  IdempotencyKeyUnique | VehicleOverlap
                         → stored = FindByKey with no transaction. If RollbackAsync
                           succeeded, on the SAME connection (one pool slot per request). If
                           it failed, log the rollback failure and the conflict as separate
                           entries and use a fresh connection (ADR 0007 rule 2b, unchanged;
                           ticket revised 2026-11-30 by human decision)
                           One attempt. If the lookup throws: log it, give no outcome, and
                           rethrow the original conflict
                           result = MapAfterRelookup(kind, stored, fingerprint, lockWait)
                           null → log Error; throw UnexpectedInsertConflictException
  BayOrTechnicianOverlap → log Error "lock protocol violated"; throw LockProtocolViolationException
  OtherConstraint | Unexpected → log Error; rethrow
```

- **Classify:**
  - `55P03` → `LockTimeout`;
  - `23505` + `appointment_idempotency_key_uq` → `IdempotencyKeyUnique`;
  - `23P01` + `appointment_vehicle_no_overlap` → `VehicleOverlap`;
  - `23P01` + bay or technician constraint → `BayOrTechnicianOverlap`;
  - `23503` / `23514` → `OtherConstraint`;
  - anything else → `Unexpected`.
- **MapAfterRelookup** (data-model §6):

  | Kind | Stored with the same fingerprint | Stored with a different fingerprint | Not stored |
  |---|---|---|---|
  | `IdempotencyKeyUnique` | `Replayed` | `KeyReused` | `null` |
  | `VehicleOverlap` | `Replayed` | `KeyReused` | `Unavailable[VehicleAlreadyBooked]` |

- **Options validation:**
  - `LockTimeoutMs` is required and > 0;
  - `LockTimeoutMs < CommandTimeoutSeconds × 1000`;
  - `MaxPoolSize` > 0;
  - `ConnectTimeoutSeconds` > 0.

  It runs through `ValidateOnStart`. The HTTP-timeout comparison is added in T6.

## Workflow

```mermaid
sequenceDiagram
  autonumber
  participant B as BookingTransaction
  participant D as PostgreSQL
  B->>D: BEGIN ISOLATION LEVEL READ COMMITTED
  B->>D: SET LOCAL lock_timeout = n
  B->>D: SELECT 1 … FOR UPDATE (QuerySingleAsync)
  alt lock row missing
    B->>D: ROLLBACK
    B-->>B: throw LockRowMissingException
  else lock wait > n
    D-->>B: 55P03
    B->>D: ROLLBACK
    B-->>B: Busy
  end
  B->>D: key check (statement 7)
  alt key stored
    B->>D: ROLLBACK
    B-->>B: Replayed / KeyReused
  end
  B->>D: overlap query (statement 8)
  B->>B: Allocation.Pick
  alt not available
    B->>D: ROLLBACK
    B-->>B: Unavailable(reasons)
  end
  B->>D: INSERT (statement 9)
  alt 23505 key / 23P01 vehicle
    B->>D: ROLLBACK
    B->>D: new statement: FindByKey
    B-->>B: MapAfterRelookup
  else 23P01 bay/technician
    B->>D: ROLLBACK
    B-->>B: throw LockProtocolViolationException
  end
  B->>D: COMMIT
  B-->>B: Confirmed
```

## Acceptance criteria

1. **Lock protocol:** a booking that waited for the lock sees the previous holder's committed
   appointment and returns an availability reason, never `23P01`. (V-10, ADR 0005 rules 1–3)
2. **Isolation explicit:** with `scheduler_app`'s default set to `repeatable read`, criterion 1
   still holds. (V-16, V-47)
   - **AI call:** proven by behaviour, since an implicit default would produce `23P01`. ADR 0007's
     literal `SHOW transaction_isolation` inside the transaction would need a test-only hook in
     production code.
3. **Lock timeout:** with `LockTimeoutMs = 500` and the lock row held by the test:
   - the booking returns `Busy` after between 500 ms and 1500 ms;
   - no row exists for its key;
   - `SHOW lock_timeout` on the same pooled connection afterwards (pool size 1) returns `0`;
   - `PgActivity.CountIdleInTransactionAsync` = 0.

   (V-13, ADR 0007 rules 2, 2a, 2b) The same AI call as criterion 2 applies to "`SHOW` inside the
   transaction": the timeout is proven by `Busy` firing at the configured time while the server
   default is 0.
4. **Error mapping:** every data-model §6 row has an integration test that produces the listed
   outcome (criteria 5–7, T4-13 to T4-18, T4-23, T4-24). The one row no request can reach
   (`23505` with the key not stored afterwards) is covered by the mapper unit test only. (V-17,
   V-29)
5. **Double violation:** with the unique key created before the exclusion constraints (shipped
   schema) **and** after them (isolated database), the result is `KeyReused`, never
   `VehicleAlreadyBooked` and never an exception. The control case (different key) gives
   `Unavailable[VehicleAlreadyBooked]`. (V-18, V-47)
6. **Bay or technician overlap** reached by bypassing the lock throws
   `LockProtocolViolationException`, logs an Error and inserts nothing. (data-model §6 row 3)
7. **Missing lock row:**
   - throws `LockRowMissingException`;
   - logs an Error with the dealership ID;
   - inserts nothing and leaves no session idle in a transaction;
   - the next booking for D1 succeeds.

   (V-28 at persistence level)
8. **Readers** map every column of the contract §3.2 representation, and return `null` for
   unknown IDs and keys. (FR-5)
9. **Review checks:** no SQL is built by concatenation or interpolation except the `SET LOCAL`
   integer; `SET LOCAL` is the first statement; `await using` for the connection and the
   transaction; `RollbackAsync` on every error path before mapping. (V-21)

## Test cases

`Category=Integration` unless marked Unit. "Hold" means the test opens its own connection (as owner
or app), begins a transaction and keeps it open until told. "Wait until blocked" means
`PgActivity.WaitForBlockedAppSessionAsync` with a 5 s timeout. There are no sleeps.

| ID | Given / When / Then | Traces to | Fails without this change because |
|---|---|---|---|
| T4-01 | Appointment inserted by `TestData`; `GetByIdAsync` → every field equal; unknown ID → `null` | AC 8 | — |
| T4-02 | `FindByIdempotencyKeyAsync` → view and 32-byte fingerprint; unknown → `null` | AC 8 | — |
| T4-03 | `LoadAsync`: valid C1/V1/OilChange/D1 → all true and facts set; each unknown ID → false or `null`; C1 + V2 → `VehicleOwnedByCustomer = false` | FR-1 | — |
| T4-04 | `GetOpeningHoursAsync(D1, 1)` → 08:00–18:00; `(D1, 7)` → `null`. `LoadResourcesAsync(D1, BrakeService)` → bays B1, B2; technicians [T1]. OilChange → T1, T2, T3 | FR-2, I-3 | — |
| T4-05 | `ListDealershipTimeZonesAsync` → D1 and D2, `Europe/London` | data-model §9 | — |
| T4-06 | Execute Oil Change D1 09:00, nothing booked → `Confirmed` B1/T1; one row with key, fingerprint, `Confirmed` | FR-3 | — |
| T4-07 | Key K stored with the same fingerprint → `Replayed`, row count unchanged; K with a different fingerprint → `KeyReused` | NFR-3, arch §3.1 item 5 | Under-lock key check missing |
| T4-08 | B1+T1 and B2+T2 booked 09:00–10:00; Execute 09:30 → `Unavailable[NoBayAvailable]`, no row | FR-4 | — |
| T4-09 | **Lock protocol:** B1+T1 booked 09–10. Hold D1 lock row and insert B2+T2 09–10 (uncommitted). Start Execute (Oil 09:30) → wait until blocked → commit the holder → result `Unavailable[NoBayAvailable]` | AC 1, V-10 | Lock skipped or combined with the read → `23P01` |
| T4-10 | **Documented counter-run** (raw SQL, no product code): the waiter `BEGIN ISOLATION LEVEL REPEATABLE READ; SELECT 1;` then lock (blocks), holder commits, waiter reads overlaps (sees 0) and inserts B2 → asserts `23P01` | AC 1, ADR 0005 "Why each rule matters" | — (documents why rule 1 exists) |
| T4-11 | **Isolation explicit:** isolated DB with `ALTER ROLE scheduler_app IN DATABASE … SET default_transaction_isolation = 'repeatable read'`; repeat T4-09 through `BookingTransaction` → `Unavailable[NoBayAvailable]` | AC 2, V-16 | An explicit `RepeatableRead` → stale snapshot → exception. An omitted level isn't caught: Npgsql 10.0.4 then starts Read Committed itself (observed 2026-11-30), so only review keeps the explicit level that ADR 0005 rule 1 requires |
| T4-12 | **Lock timeout:** options `LockTimeoutMs=500`, `MaxPoolSize=1`; hold D1 lock row; Execute → `Busy` in 500–1500 ms; no row for key; release; `SHOW lock_timeout` via the same data source → `0`; idle-in-transaction count 0 | AC 3, V-13 | No `SET LOCAL` → waits up to the Command Timeout. A plain `SET` isn't caught here: the rollback undoes it, and Npgsql resets pooled connections (observed 2026-11-30). `Execute__CommittedBooking__LeavesNoLockTimeoutOnTheConnection` catches it |
| T4-13 | **Bay or technician overlap bypassing the lock** (theory): owner holds an uncommitted insert, without taking the lock, of (a) B1 + T3 09–10, or (b) B2 + T1 09–10, other vehicle; Execute Oil 09:00 (picks B1/T1) → wait until blocked → commit holder → `LockProtocolViolationException`; one Persistence Error log; no row for key | AC 6 | `23P01` mapped to availability or leaked |
| T4-14 | **Vehicle at another dealership, key not stored:** owner holds an uncommitted insert of V1 at D2 09–10 (key K2); Execute V1 at D1 09:00 (key K1) → blocked → commit → `Unavailable[VehicleAlreadyBooked]` | AC 4, V-08 (deterministic), V-47 | Vehicle `23P01` → server error |
| T4-15 | **Same key at another dealership, different payload:** owner holds an uncommitted insert with K at D2 (other vehicle); Execute with K at D1 → blocked → commit → `KeyReused` | AC 4, V-04 (deterministic) | Re-lookup missing |
| T4-16 | **Same key and fingerprint inserted by a bypassing writer** (defensive row): owner holds K with the identical request (B2/T2) → Execute → commit → `Replayed` | AC 4, data-model §6 row 1 | Replay case unmapped |
| T4-17 | **Double violation:** owner holds K + V1 at D2, overlapping, different payload; Execute K + V1 at D1 → `KeyReused`. Repeat in an isolated DB where `appointment_idempotency_key_uq` is dropped and re-added (so it's created after the exclusions) → `KeyReused`. Control: different key → `Unavailable[VehicleAlreadyBooked]` | AC 5, V-18 | Outcome depends on which error PostgreSQL reports |
| T4-18 | **Missing lock row:** isolated DB; owner adds dealership D9 with hours, a bay and a qualified technician, no lock row; Execute → `LockRowMissingException`; a Persistence-category Error log contains D9's ID; 0 rows for D9 and for the key; idle-in-transaction 0; Execute for D1 → `Confirmed` | AC 7, V-28 | `ExecuteAsync` for the lock → booking inserted unlocked |
| T4-19 | *Unit:* `Classify` theory over (SQLSTATE, constraint) → kind, for every §6 row | AC 4 | Mapping scattered |
| T4-20 | *Unit:* `MapAfterRelookup` theory over the table in Implementation notes (6 cells) | AC 4, V-29 | — |
| T4-21 | *Unit:* options validation: lock timeout missing / 0 / ≥ command timeout → validation error | ADR 0007 rule 2a | Optional timeout |
| T4-22 | *Review:* `grep -nE '\$"|" *\+|\+ *"' src/Keyloop.Scheduler.Persistence` → only `Sql.SetLockTimeout`. The other V-21 items (`SET LOCAL` first, `await using`, explicit `RollbackAsync` before mapping) are reviewer checks in the DoD, as ADR 0007 states them | AC 9, V-21 | — |
| T4-23 | **`lock_timeout` bounds implicit waits:** `LockTimeoutMs=500`; owner holds an uncommitted V1 insert at D2 for 2 s; Execute V1 at D1 → insert waits on the exclusion check → `Busy` after 500–1500 ms; no row for the key | V-47 | Implicit waits unbounded |
| T4-24 | **Constraint rows reached by a bad request** (theory, bypassing Application): (a) `Resources.QualifiedTechnicians` contains T2 for Brake Service → `23503` `appointment_technician_qualified_fk`; (b) `Interval` with start = end → `23514` `appointment_interval_ck`. Each → the `PostgresException` is rethrown, Error log, no row, idle-in-transaction 0 | AC 4, V-29 | FK/check errors swallowed or mis-mapped |

## Steps

- [ ] Add the ports and DTOs to Application (code-layout §3.2) and `PgActivity` to TestSupport.
- [ ] Write T4-19 to T4-21, run (fail), implement `InsertErrorMapper` and `PersistenceOptions` validation, run (pass).
- [ ] Write T4-01 to T4-05, run (fail), implement `Sql`, the readers and `AddPersistence`, run (pass).
- [ ] Write T4-06 to T4-08, run (fail), implement `BookingTransaction.ExecuteAsync` per the algorithm above, run (pass).
- [ ] Write T4-09 to T4-18, T4-23 and T4-24 and run them; each must pass. For T4-09, T4-11, T4-12 and T4-18, apply the mutation in "Fails without" in a scratch change and watch the test fail, then revert. Record that in the report.
- [ ] Run T4-22 and `scripts/verify.sh`: exit 0.
- [ ] Commit: `USC: T4 persistence and booking transaction`.

## How to test

```bash
dotnet test tests/Keyloop.Scheduler.Persistence.Tests                        # Docker running
dotnet test tests/Keyloop.Scheduler.Persistence.Tests -- --filter-trait "Category=Unit"   # mapper only
```

Manual check: during T4-12, run
`docker exec <container> psql -U postgres -d scheduler -c "select usename, state, wait_event_type from pg_stat_activity"`
and see the app session waiting on `Lock`, then disappear after `Busy`.

## Definition of done

- [ ] AC 1–9 hold; T4-01 to T4-24 pass; mutation checks recorded.
- [ ] `project-code-review` in a fresh subagent with the diff, ADR 0005, ADR 0007 and data-model §5–6, §10 → no blocking findings. The reviewer checks V-21 explicitly.
- [ ] AGENTS.md §8 report. Update the ADR 0007 open assumptions (exclusion waits; `lock_timeout` bounds implicit waits; `BeginTransactionAsync` level) with the observed result, as a log entry. The accepted ADR is not edited.

## Open bugs

- **BUG-1** (found by T8-04, 2026-11-30; fixed in code 2026-12-02 under
  [ADR 0011](../adr/0011-insert-deadlock-is-a-vehicle-conflict.md), awaiting review and the design
  doc edits it lists): a same-vehicle race between two dealerships can end in `40P01` (deadlock)
  instead of `23P01`, and the loser got `500`. Details:
  [`test-results.md`](../verification/test-results.md#bug-1-a-same-vehicle-race-can-answer-500).
  Tests added with the fix:
  - `InsertErrorMapperTests`: `40P01` from the insert → `InsertDeadlock`, from anywhere else →
    `Unexpected`; the three outcomes after the key lookup (replay, key reuse, vehicle already
    booked).
  - `BookingDeadlockTests`: the forced cycle gives `VehicleAlreadyBooked` and logs the
    `BookingInsertDeadlock` warning; a `40P01` raised at statement 7 stays unexpected (`BookingDatabaseError`,
    the error is rethrown).
  - **T4-25** (`Schema/IndexOrderTests`): `appointment_idempotency_key_uq` comes before the three
    exclusion constraints in OID order (ADR 0011 rule 3).
