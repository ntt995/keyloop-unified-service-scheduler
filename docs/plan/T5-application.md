# T5 — Application: booking orchestration and outcome reporting

- **Status:** Done (2026-11-30). The
  [integration gate](#integration-gate-required-after-merging-t4) passed ·
  **Depends on:** T3 (rules), T4 (ports and DTOs) · **Touches:**
  `src/Keyloop.Scheduler.Application`, `tests/Keyloop.Scheduler.Application.Tests`,
  `src/Keyloop.Scheduler.Api/Program.cs`, `tests/Keyloop.Scheduler.Api.Tests`
- **Design refs:** [`architecture.md`](../design/architecture.md) §3.1 booking order items 2–7, §3.4,
  §7; [`api-contract.md`](../design/api-contract.md) §2.3, §4 ("Cancellation in the booking path");
  [`code-layout.md`](../design/code-layout.md) §3.2, §4, §5; ADR
  [0003](../adr/0003-http-json-api-with-idempotency-keys.md) Verification

## Goal and why

Application decides **the order** in which a booking is judged:
1. the replay lookup comes before the time-sensitive rules, so a retry after the start time still
   returns the original (NFR-3);
2. then stage-3 rules, so they don't hold the lock;
3. then the transaction.

It also decides each outcome and reports its facts, once per request, through `IBookingOutcomeSink`.
The Api turns those facts into the one log event that makes a failed booking debuggable (NFR-7,
code-layout §5). Fake ports make this logic testable without a database. The SQL itself was
proven in T4.

## Scope

**In:**
- `BookingService.CreateAsync`, `AppointmentQueries.GetAsync`, the `BookingOutcome` types,
  `IBookingOutcomeSink`, `BookingOutcomeFacts`, `BookingOutcomeKind`, `FailedTransactionLockWait`.
- Registering `BookingService` and `AppointmentQueries` in the Api's `Program.cs`. There is no
  `AddApplication`: Application has no DI package (code-layout §2, revised 2026-11-30).
- A recording `IBookingOutcomeSink` fake in `Application.Tests/Fakes/`. `FakeClock` already exists
  (T2).

**Out:** parsing and HTTP (T6). The logging adapter, `BookingLog`, and the `ValidationFailed` record
are in the Api (T6, code-layout §5). Application references no logging package (code-layout §2).

## Implementation notes

`CreateAsync(command, ct, clientAborted)` follows `architecture.md` §3.1:
1. `fingerprint = RequestFingerprint.Compute(...)`.
2. `stored = reader.FindByIdempotencyKeyAsync(key, ct)`. If found, return `Created(stored)` when the
   fingerprints are equal (`CryptographicOperations.FixedTimeEquals` or `SequenceEqual`), otherwise
   `KeyReused`. Record `Replayed` / `KeyReused` with `LockWait = TimeSpan.Zero`. **No reference data or clock is
   read before this step.**
3. `refs = referenceData.LoadAsync(command, ct)`. Resolve the zone with
   `TimeZoneInfo.FindSystemTimeZoneById(refs.Dealership.TimeZoneId)` when the dealership is known.
   If both the dealership and the service type are known, compute the interval and load
   `GetOpeningHoursAsync(dealershipId, OpeningHoursRule.LocalIsoDayOfWeek(interval.StartUtc, zone), ct)`.
4. `rules = BookingRules.Evaluate(inputs, timeProvider.GetUtcNow())`. If any rule fails, return
   `Rejected(rules)` and record `Rejected`.
5. `resources = referenceData.LoadResourcesAsync(dealershipId, serviceTypeId, ct)`.
6. `result = bookingTransaction.ExecuteAsync(new BookingTransactionRequest(..., Guid.CreateVersion7()))`.
   No token is passed; the port has none (contract §4).
7. Map `Confirmed` / `Replayed` → `Created`, `KeyReused` → `KeyReused`, `Unavailable` →
   `Unavailable`, `Busy` → `Busy`, and record each with the result's `LockWait`.
8. On an exception from any port: record outcome `Error` with whatever facts are known, and let it
   through unchanged (code-layout §4). The Api adapter chooses the Error level. One exception to
   `Error`: an `OperationCanceledException` before step 6, with `clientAborted` cancelled, is
   recorded as `Cancelled`.
9. **Lock wait:** zero until step 6 starts. From then it's the result's `LockWait`, or, if the
   transaction throws, `FailedTransactionLockWait.Find(exception)`: `null` if nothing was attached.

**Recording an outcome** means one `IBookingOutcomeSink.Record(new BookingOutcomeFacts(...))` call
per `CreateAsync`, with exactly the code-layout §3.2 / §5 facts. `Reasons` is
`codes.Select(ToCode).ToArray()` (contract codes, empty if none). `ServiceBayId` and
`TechnicianId` are set only for `Confirmed` and `Replayed`. If `Record` throws, the failure goes to
standard error and the caller still gets the booking's result or its own exception.

## Integration gate (required after merging T4)

**This is a gate** (human decision, 2026-11-30). Once the T4 and T5 branches are in one tree, every
box in the [checklist](#checklist) must be ticked, with the full verification suite green, before T5
is done or T6 starts. A clean build alone doesn't pass it.

**Passed on 2026-11-30:** every box is ticked, and `scripts/verify.sh` ran 324 tests with none
failed or skipped. T6 still needs human approval to start. A later change to either branch's code
needs the suite run again.

T4 was merged from `main` (`0107d37`) on 2026-11-30. T5 had been built against a placeholder copy of
T4's ports, `T4PortsPlaceholder.cs`, which was deleted in the merge.

### What the compiler can't check

T5's fakes **assume** the behaviour below, and a matching signature doesn't prove any of it. Each
row names the Persistence integration tests that do. "Service" means
`BookingServiceIntegrationTests`, which runs the real `BookingService` over the real adapters, and
"LockWaitOnFailure" means `BookingLockWaitOnFailureTests`.

| # | T5 relies on | If it's wrong | Proved by |
|---|---|---|---|
| I-A | `FindByIdempotencyKeyAsync` returns `null` for an unknown key, and `Fingerprint` is the stored `request.Fingerprint`, byte for byte | A replay is reported as `KeyReused` | T4-02 (`ReaderTests`), T4-06; Service: booked, retried, key reused |
| I-B | `LoadAsync` returns a `null` `ServiceType` or `Dealership` for an unknown ID, and doesn't throw | `500` instead of `BOOKING_REJECTED` | T4-03; Service: unknown service type and dealership |
| I-C | `GetOpeningHoursAsync` returns `null` for a closed day. Otherwise the row's `IsoDayOfWeek` is the day requested | `OpeningHoursRule.IsWithin` throws `ArgumentException` | T4-04; Service: closed day |
| I-D | `AppointmentView` times have `DateTimeKind.Utc` | Wrong `EndAtUtc` in the outcome log and the response | T4-01 (fetch); Service: booked, retried, key reused (new, replayed and fetched views) |
| I-E | `ExecuteAsync` returns every expected outcome as a value and throws only for unexpected failures. `LockWait` is the measured wait | Wrong `Outcome` or `LockWaitMs` in the log | T4-06 to T4-08, T4-12, T4-14 to T4-17 (values after a conflict), `Execute__SlowRollbackAfterALockTimeout__LockWaitLeavesTheRollbackOut`; Service: waited for the lock, and a stored key found after a lock wait |
| I-F | The inserted row's ID is `request.NewAppointmentId` | `Confirmed` returns an ID that isn't stored | T4-06; Service: booked, retried, key reused |
| I-G | Whatever `ExecuteAsync` throws carries `FailedTransactionLockWait` (code-layout §3.2): the measured wait once statement 6 was sent, the wait so far if statement 6 itself failed, and zero if it failed before that | `LockWaitMs` is `null` for every failed transaction | LockWaitOnFailure; T4-18, T4-24 and `Execute__RollbackAndNewConnectionBothFail__...`; Service: session ended during the lock wait |
| I-H | A reader whose token is cancelled while its statement is blocked throws `OperationCanceledException` | A client disconnect is recorded as `Error` | Service: every statement of the booking and fetch reads, blocked and cancelled, and a disconnect recorded as `Cancelled` |

T4 didn't attach the lock wait (I-G), so the integration added it. One outer `try`/`catch` in
`BookingTransaction.ExecuteAsync` attaches it to whatever the method throws. A `finally` right
after statement 6 stops the stopwatch before any `catch` or rollback runs. The transaction is
still one method (ADR 0007 rule 5).

I-H doesn't cover opening a connection. In a review probe (2026-11-30), cancelling while Npgsql
connected to a server that never answered threw `NpgsqlException` after the connect timeout. That
is recorded as `Error`, which fits AC 8: it's a real failure.

### Checklist

- [x] Merge T4. The two conflicts kept both sides: the two "Revised 2026-11-30" bullets in the
      code-layout header, and the T6 composition bullet, which takes T5's text with T4's
      `AddPersistence(options)` and its binding sentence.
- [x] Delete `T4PortsPlaceholder.cs` and keep T4's declarations. With the file still there, the
      build failed on the duplicate names.
- [x] Fix any compile errors in `BookingService`, `AppointmentQueries`,
      `Application.Tests/Fakes/` and `Api.Tests/CompositionTests.cs`. There were none.
- [x] I-A: unknown key gives `null`; the stored fingerprint comes back byte for byte.
- [x] I-B: an unknown service type or dealership comes back as `null`.
- [x] I-C: a closed day gives `null`; otherwise the row is for the day requested.
- [x] I-D: appointment times have `DateTimeKind.Utc`.
- [x] I-E: expected outcomes are values, and `LockWait` is the measured wait.
- [x] I-F: the stored row's ID is `NewAppointmentId`.
- [x] I-G: add the attach calls to Persistence, test first, with an integration test that reads the
      wait from the thrown exception, including one failure after a real lock wait.
- [x] I-H: an integration test cancels a reader that is blocked in the database.
- [x] For each of I-A to I-H, name the T4 or integration test that proves it (table above).
- [x] Check that T4 didn't also declare a T5 type (`IBookingOutcomeSink`, `BookingOutcomeFacts`,
      `BookingOutcomeKind`, `BookingOutcome`, `FailedTransactionLockWait`). It didn't.
- [x] If T4 still uses `AssemblyMarker`, which T5 removed, point it at `BookingService`. It doesn't.
- [x] Run the full `scripts/verify.sh`, with Docker and without `VERIFY_SKIP_INTEGRATION`: exit 0,
      no skipped tests.
- [x] Human decision: does "telemetry can't change the result" cover Persistence's own log calls?
      **Yes** (2026-11-30). Before the fix, an `ILogger` that throws turned a lock timeout from
      `Busy` into an `AggregateException`. `BookingTransactionLog` now guards every call
      (code-layout §4). Proved by `BookingLoggingFailureTests` (each logging path against
      PostgreSQL), `BookingTransactionLogTests` (every log method, with and without a working
      standard error) and the service test for `Busy` with broken logging. This also adds the
      database test for `UnexpectedInsertConflictException`.
- [x] Run `project-code-review` on the integration changes: no blocking findings. The first pass
      found one (two untested stopwatch stops). The re-review of `144fa44` found none. A fresh review
      of the Persistence telemetry change (`f5b1ca9`) found none either. Its smaller findings, in
      docs, two messages and a test, were fixed afterwards.
- [x] Remove the warning at the top of this file.

### For T6

The matching changes are in [T6](T6-api.md): the registrations, the client-only token,
`Cancelled` and an unknown lock wait.

### Mutation checks at integration (2026-11-30)

Each change was applied on its own to Persistence, and the file was restored afterwards. Five test
classes were run each time: `BookingServiceIntegrationTests`, `BookingLockWaitOnFailureTests`,
`BookingErrorMappingTests`, `BookingLoggingFailureTests` and `BookingTransactionLogTests`. Every
change made at least one test fail.

| Mutation | Gate item |
|---|---|
| The stored fingerprint isn't returned as stored | I-A |
| An unknown dealership throws | I-B |
| A closed day returns another day's window | I-C |
| Stored times lose their UTC kind | I-D |
| The lock wait isn't measured | I-E |
| The row is stored under another ID | I-F |
| Nothing is attached to a thrown exception | I-G |
| The stopwatch isn't stopped after statement 6 | I-G |
| The lookup never finds a stored key | I-A |
| No lock wait on the under-lock key check | I-E |
| No lock wait on outcomes decided after a conflict | I-E |
| A later reference query, or the qualified-technician query, ignores the token | I-H |
| Appointment reads, or reference reads, ignore the token | I-H |
| Persistence log calls, or their standard-error fallback, not guarded | telemetry |
| One log method bypasses the guard | telemetry |
| A lost log record isn't reported | telemetry |

### Mutation checks (2026-11-30)

Each change was applied on its own to the code, that project's tests (Application or Api) were run,
and the file was restored. Every one made at least one test fail.

| Mutation | Failing tests include |
|---|---|
| Replay lookup moved after `BookingRules.Evaluate` | T5-02, T5-04 |
| `.WaitAsync(ct)` on the transaction | T5-09 |
| `Guid.NewGuid()` for the appointment ID | T5-13 |
| UTC day used for opening hours | T5-06 |
| Year-9999 guard removed | the unrepresentable-end test |
| Recorded only on success, no `finally` | T5-08, T5-10 (Error) |
| Extra member on `BookingOutcomeFacts` | T5-11 |
| Logged start not converted to UTC | the non-UTC-offset test |
| A failed transaction leaves `LockWait` at zero | T5-14 (40 ms), T5-15 |
| The attached lock wait is ignored | T5-14 |
| An unknown lock wait is read as zero | T5-15 |
| A disconnect recorded as `Error` | T5-16 |
| The request token used to detect a disconnect | T5-17 (request timeout) |
| Any failure after a disconnect recorded as `Cancelled` | T5-18 |
| A transaction failure can be `Cancelled` | T5-19 |
| Sink called without the guard | T5-20, T5-21 |
| Sink failure swallowed silently | T5-20, T5-21 |
| Plain type registrations in `Program` | T5-23 |
| Services not registered, or registered as transient | T5-22 |
| `LockWait` not set to `null` before the transaction | T5-27 |
| The result's lock wait kept only if mapping succeeds | T5-26 |
| The standard-error fallback not guarded | T5-24, T5-25 |
| A DI package added to Application | T1-02 (its forbidden prefix is now `Microsoft.Extensions`) |

## Workflow

```mermaid
flowchart TD
  s([CreateAsync]) --> f[fingerprint]
  f --> r{stored for key?}
  r -- same fingerprint --> c1[Created original, record Replayed]
  r -- different --> k1[KeyReused, record KeyReused]
  r -- none --> ref[load reference data + opening hours for local ISO day]
  ref --> ev{BookingRules.Evaluate with clock now}
  ev -- failures --> rej[Rejected all rules, record Rejected]
  ev -- pass --> res[load bays + qualified technicians]
  res --> tx[IBookingTransaction.ExecuteAsync, no token]
  tx --> m{result}
  m -- Confirmed/Replayed --> c2[Created, record with bay/tech/lock wait]
  m -- KeyReused --> k2[KeyReused]
  m -- Unavailable --> u[Unavailable reasons]
  m -- Busy --> b[Busy]
  tx -- exception --> e[record Error with the attached lock wait or null, rethrow]
  ref -- client disconnected --> x[record Cancelled, rethrow]
```

The `Cancelled` path can start at any read, including the replay lookup and the load of bays and
technicians. Any other exception from a read is recorded as `Error`.

## Acceptance criteria

1. Steps run in the order above. A stored key is answered before any reference read or clock
   read. (arch §3.1 item 2, NFR-3)
2. Retry after the start time: book for 14:00 with the clock at 13:59; the response is lost; the
   retry at 14:01 with the same key and payload returns `Created` with the original appointment,
   not `Rejected[StartInPast]`. (V-03 at unit level, ADR 0003)
3. A stage-3 failure returns every failed rule and never calls `LoadResourcesAsync` or the
   transaction. (V-37, contract §2.3)
4. The booking transaction receives no cancellation token. Cancelling the request token while the
   transaction runs doesn't change its outcome. (contract §4, RF-5)
5. Exactly one `IBookingOutcomeSink.Record` call per `CreateAsync`, with the code-layout §5 facts.
   `Reasons` uses contract codes. `BookingOutcomeFacts` has no member other than the listed ones; no
   names or free text from the request. (V-43, NFR-7, AGENTS.md §6)
6. The new appointment ID is a UUID version 7. (data-model §1)
7. An exception from a port is recorded as outcome `Error`, or `Cancelled` under AC 8, and rethrown
   unchanged. (AGENTS.md §6: no swallowing)
8. A client disconnect that ends a read is recorded as `Cancelled`. A request timeout, any other
   cancellation, a real failure and anything thrown by the transaction stay `Error`. (human decision
   2026-11-30, contract §4)
9. A transaction that throws records its attached lock wait, or `null` if there is none, never an
   assumed zero. (NFR-7, arch §7)
10. A sink that throws changes neither the result nor the exception the caller gets, and the failure
    is written to standard error. (AGENTS.md §6)
11. The Api's composition root registers `BookingService` and `AppointmentQueries` as singletons,
    and the app still starts before the ports are registered. (code-layout §3.4)

## Test cases

All are `Category=Unit`, with hand-written fakes for the three ports and a recording
`IBookingOutcomeSink` that keeps every `BookingOutcomeFacts` it receives (no mocking library), plus
the `FakeClock` baseline from the [shared conventions](README.md#shared-test-conventions).

| ID | Given / When / Then | Traces to | Fails without this change because |
|---|---|---|---|
| T5-01 | Valid command, nothing stored, refs valid → `Created`; fake transaction received the interval `[09:00Z,10:00Z)`, fingerprint = `RequestFingerprint.Compute(...)`, resources from the fake | AC 1 | — |
| T5-02 | Key stored with the same fingerprint → `Created(stored)`; `LoadAsync`, `GetOpeningHoursAsync` and the transaction never called (counters on the fakes); `FakeClock.UtcNowCalls == 0` | AC 1 | Replay after rules |
| T5-03 | Key stored with a different fingerprint → `KeyReused`; no transaction | AC 1, NFR-3 | — |
| T5-04 | Clock 13:59, book 14:00 → `Created`; fake reader now returns that booking; clock 14:01, same command → `Created`, same appointment ID | AC 2, V-03 | Time rules before replay |
| T5-05 | Unknown service type + start in past → `Rejected[ServiceTypeNotFound, StartInPast]`; `LoadResourcesAsync` and the transaction not called; `GetOpeningHoursAsync` not called | AC 3 | Availability evaluated after a rule failure |
| T5-06 | Start 2026-06-06T23:30Z (Sunday 00:30 BST) at D1 → `GetOpeningHoursAsync(D1, 7)` called | AC 1, data-model §9 | UTC day used |
| T5-07 | Theory: transaction returns each `BookingTransactionResult` subtype → the matching `BookingOutcome` | AC 1 | — |
| T5-08 | Transaction throws `InvalidOperationException` → same exception propagates; the sink recorded exactly one `BookingOutcomeFacts` with `Outcome=Error` | AC 7 | Swallowed or double-recorded |
| T5-09 | Fake transaction cancels the request's `CancellationTokenSource` while executing → outcome still `Created`; no `OperationCanceledException` | AC 4, RF-5 | Token threaded into the transaction |
| T5-10 | For each outcome (Confirmed, Replayed, KeyReused, Rejected, Unavailable, Busy, Error) → exactly one recorded `BookingOutcomeFacts`; expected `Outcome`; `IdempotencyKey`, `DealershipId`, `ServiceTypeId`, `StartAtUtc` from the command and `EndAtUtc` from the interval; `Reasons` e.g. [`SERVICE_TYPE_NOT_FOUND`, `START_IN_PAST`]; `ServiceBayId`/`TechnicianId` only when confirmed or replayed; `LockWait` equals the fake's value (zero before the transaction) | AC 5, V-43 | Missing facts |
| T5-11 | Reflection over `BookingOutcomeFacts`: its public properties are exactly {`Outcome`, `IdempotencyKey`, `DealershipId`, `ServiceTypeId`, `StartAtUtc`, `EndAtUtc`, `Reasons`, `ServiceBayId`, `TechnicianId`, `LockWait`}; no member is an `Exception` | AC 5 | Extra or personal fields |
| T5-12 | `AppointmentQueries.GetAsync`: found → view; unknown → `null` | FR-5 | — |
| T5-13 | `BookingTransactionRequest.NewAppointmentId.Version == 7` | AC 6 | `Guid.NewGuid()` used |
| T5-14 | Theory: the transaction throws with 40 ms, or zero, attached → recorded `LockWait` is that value; same exception | AC 9 | Zero or `null` whatever was attached |
| T5-15 | The transaction throws with nothing attached → recorded `LockWait` is `null` | AC 9 | Unknown reported as zero |
| T5-16 | Theory over the four reads: client disconnects, the read throws `OperationCanceledException` → same exception; `Cancelled`; `LockWait` zero | AC 8 | A disconnect reported as a system error |
| T5-17 | Theory: `OperationCanceledException` with the client still connected (request timeout, or no token cancelled) → `Error` | AC 8, contract §4 | The request token used to detect a disconnect |
| T5-18 | Client disconnected, a read throws `TimeoutException` → `Error` | AC 8 | Any failure after a disconnect called `Cancelled` |
| T5-19 | Client disconnected, the transaction throws `OperationCanceledException` → `Error` | AC 8 | The transaction's failure blamed on the client |
| T5-20 | The sink throws after a confirmed booking → `Created`; standard error names the outcome, the key and the sink's failure | AC 10 | A committed booking returned as an error |
| T5-21 | The sink throws after a transaction failure → the transaction's exception propagates | AC 10 | The sink's exception replaces it |
| T5-22 | `Api.Tests`: `Program` with fake ports resolves both services as singletons | AC 11 | Not registered |
| T5-23 | `Api.Tests`: `Program` starts in Development with no ports registered | AC 11 | Plain registrations fail build-time validation |
| T5-24 | The sink throws, and writing to standard error throws too → still `Created` | AC 10 | The fallback's exception replaces the result |
| T5-25 | The sink throws an exception whose `ToString` throws → still `Created` | AC 10 | Formatting the report replaces the result |
| T5-26 | The result can't be mapped (undefined reason) → `Error` with the result's `LockWait` | AC 9 | Zero recorded after the transaction ran |
| T5-27 | The transaction returns no result → recorded `LockWait` is `null` | AC 9 | Zero recorded after the transaction ran |

## Steps

- [x] Write the port fakes in `Application.Tests/Fakes/`.
- [x] Write T5-01 to T5-07 and T5-13, run (fail), implement `BookingService` and the outcome types, run (pass).
- [x] Write T5-08 to T5-11, run (fail), implement the outcome recording through `IBookingOutcomeSink` and the error path, run (pass). T5-11 passed at once, because it only checks a declaration; a mutation showed that it can fail.
- [x] Write T5-12, implement `AppointmentQueries`, run (pass).
- [x] Mutation check: move the replay lookup after `BookingRules.Evaluate`, and T5-02 and T5-04 fail. Revert.
- [x] Run `VERIFY_SKIP_INTEGRATION=1 scripts/verify.sh`, then the full run: exit 0.
- [x] Commit: `USC: T5 application booking orchestration`.

## How to test

```bash
dotnet test tests/Keyloop.Scheduler.Application.Tests     # no Docker needed
```

Expected: all T5 tests pass. T5-10's output shows one recorded `BookingOutcomeFacts` per outcome.

## Definition of done

- [x] AC 1–11 hold; T5-01 to T5-27 pass; mutation check recorded.
- [x] `project-code-review` in a fresh subagent (diff + architecture §3.1, §7 + contract §2.3, §4 + code-layout §3.2, §5) → no blocking findings.
- [x] AGENTS.md §8 report (given to the human with the completion report).
