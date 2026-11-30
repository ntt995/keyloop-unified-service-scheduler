# T5 — Application: booking orchestration and outcome reporting

- **Status:** Built against T4 placeholders; not done (T4 integration and `AddApplication` open) ·
  **Depends on:** T3 (rules), T4 (ports and DTOs) · **Touches:**
  `src/Keyloop.Scheduler.Application`, `tests/Keyloop.Scheduler.Application.Tests`
- **Design refs:** [`architecture.md`](../design/architecture.md) §3.1 booking order items 2–7, §3.4,
  §7; [`api-contract.md`](../design/api-contract.md) §2.3, §4 ("Cancellation in the booking path");
  [`code-layout.md`](../design/code-layout.md) §3.2, §4, §5; ADR
  [0003](../adr/0003-http-json-api-with-idempotency-keys.md) Verification

> **⚠ T4 integration pending.** T5 was started before T4 landed (human instruction, 2026-11-30). It's
> tested only against fake ports. See [Integration with T4](#integration-with-t4-pending).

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
  `IBookingOutcomeSink`, `BookingOutcomeFacts`, `BookingOutcomeKind`, and
  `AddApplication(IServiceCollection)`.
- A recording `IBookingOutcomeSink` fake in `Application.Tests/Fakes/`. `FakeClock` already exists
  (T2).

**Out:** parsing and HTTP (T6). The logging adapter, `BookingLog`, and the `ValidationFailed` record
are in the Api (T6, code-layout §5). Application references no logging package (code-layout §2).

## Implementation notes

`CreateAsync(command, ct)` follows `architecture.md` §3.1:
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
8. On an exception from steps 3–6: record outcome `Error` with whatever facts are known, then rethrow
   (code-layout §4). The Api adapter chooses the Error level.

**Recording an outcome** means one `IBookingOutcomeSink.Record(new BookingOutcomeFacts(...))` call
per `CreateAsync`, with exactly the code-layout §3.2 / §5 facts. `Reasons` is
`codes.Select(ToCode).ToArray()` (contract codes, empty if none). `ServiceBayId` and
`TechnicianId` are set only for `Confirmed` and `Replayed`.

## Integration with T4 (pending)

### What T5 borrows from T4

All of it is in one file, `src/Keyloop.Scheduler.Application/T4PortsPlaceholder.cs`. The types are
transcribed from [`code-layout.md`](../design/code-layout.md) §3.2.

| Borrowed type | Used by T5 in |
|---|---|
| `IAppointmentReader` | `BookingService` (replay lookup), `AppointmentQueries` |
| `IReferenceDataReader` | `BookingService` (`LoadAsync`, `GetOpeningHoursAsync`, `LoadResourcesAsync`) |
| `IBookingTransaction` | `BookingService` |
| `CreateAppointmentCommand`, `AppointmentView`, `ServiceTypeRef`, `ResourceRef`, `StoredBooking` | `BookingService`, `BookingOutcome`, test fakes |
| `ServiceTypeFacts`, `DealershipFacts`, `BookingReferenceData`, `BookingResources` | `BookingService`, test fakes |
| `BookingTransactionRequest`, `BookingTransactionResult` | `BookingService`, test fakes |

### What the compiler can't check

T5's fakes **assume** the behaviour below. A matching signature doesn't prove any of it, so check
each row against T4's code and tests.

| # | T5 relies on | If it's wrong |
|---|---|---|
| I-A | `FindByIdempotencyKeyAsync` returns `null` for an unknown key, and `Fingerprint` is the stored `request.Fingerprint`, byte for byte | A replay is reported as `KeyReused` |
| I-B | `LoadAsync` returns a `null` `ServiceType` or `Dealership` for an unknown ID, and doesn't throw | `500` instead of `BOOKING_REJECTED` |
| I-C | `GetOpeningHoursAsync` returns `null` for a closed day. Otherwise the row's `IsoDayOfWeek` is the day requested | `OpeningHoursRule.IsWithin` throws `ArgumentException` |
| I-D | `AppointmentView` times have `DateTimeKind.Utc` | Wrong `EndAtUtc` in the outcome log and the response |
| I-E | `ExecuteAsync` returns every expected outcome as a value and throws only for unexpected failures. `LockWait` is the measured wait | Wrong `Outcome` or `LockWaitMs` in the log |
| I-F | The inserted row's ID is `request.NewAppointmentId` | `Confirmed` returns an ID that isn't stored |

### Checklist

- [ ] Merge T4, then delete `T4PortsPlaceholder.cs` and keep T4's declarations. Delete it even if
      the build passes: types declared in another namespace don't collide with it.
- [ ] Fix any compile errors in `BookingService`, `AppointmentQueries` and
      `Application.Tests/Fakes/`. If a signature differs from code-layout §3.2, that document wins.
- [ ] Check I-A to I-F against T4.
- [ ] Check that T4 didn't also declare a T5 type (`IBookingOutcomeSink`, `BookingOutcomeFacts`,
      `BookingOutcomeKind`, `BookingOutcome`).
- [ ] If T4 still uses `AssemblyMarker`, which T5 removed, point it at `BookingService`.
- [ ] Run the full `scripts/verify.sh`: exit 0.
- [ ] Remove the warning at the top of this file.

### Also open: `AddApplication`

`AddApplication(IServiceCollection)` is **not implemented**. `IServiceCollection` isn't part of
`Microsoft.NETCore.App` (a scratch build on SDK 10.0.201 fails with CS0234 and CS0246), but
code-layout §2 gives Application no packages. T1 found the same problem with `ILogger`. This needs a
human decision before T6 wires up the Api.

### For T6

`LoggingBookingOutcomeSink` must not throw. `BookingService` calls `Record` from a `finally` block,
so an exception from it would replace the booking's own failure.

### Mutation checks (2026-11-30)

Each change was applied on its own to the code, the Application tests were run, and the file was
restored. Every one made at least one test fail.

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
  tx -- exception --> e[record Error, rethrow]
```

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
7. An exception from a port is recorded as outcome `Error` and rethrown unchanged. (AGENTS.md §6: no
   swallowing)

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

## Steps

- [ ] Write the port fakes in `Application.Tests/Fakes/`.
- [ ] Write T5-01 to T5-07 and T5-13, run (fail), implement `BookingService` and the outcome types, run (pass).
- [ ] Write T5-08 to T5-11, run (fail), implement the outcome recording through `IBookingOutcomeSink` and the error path, run (pass).
- [ ] Write T5-12, implement `AppointmentQueries`, run (pass).
- [ ] Mutation check: move the replay lookup after `BookingRules.Evaluate`, and T5-02 and T5-04 fail. Revert.
- [ ] Run `VERIFY_SKIP_INTEGRATION=1 scripts/verify.sh`, then the full run: exit 0.
- [ ] Commit: `USC: T5 application booking orchestration`.

## How to test

```bash
dotnet test tests/Keyloop.Scheduler.Application.Tests     # no Docker needed
```

Expected: all T5 tests pass. T5-10's output shows one recorded `BookingOutcomeFacts` per outcome.

## Definition of done

- [ ] AC 1–7 hold; T5-01 to T5-13 pass; mutation check recorded.
- [ ] `project-code-review` in a fresh subagent (diff + architecture §3.1, §7 + contract §2.3, §4 + code-layout §3.2, §5) → no blocking findings.
- [ ] AGENTS.md §8 report.
