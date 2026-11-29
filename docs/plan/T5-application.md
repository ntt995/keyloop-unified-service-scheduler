# T5 — Application: booking orchestration and the outcome log

- **Status:** Blocked on T4 · **Depends on:** T3 (rules), T4 (ports and DTOs) · **Touches:**
  `src/Keyloop.Scheduler.Application`, `tests/Keyloop.Scheduler.Application.Tests`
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

It also emits the one outcome event that makes a failed booking debuggable (NFR-7). Fake ports make
this logic testable without a database. The SQL itself was proven in T4.

## Scope

**In:**
- `BookingService.CreateAsync`, `AppointmentQueries.GetAsync`, the `BookingOutcome` types,
  `BookingLog`, and `AddApplication(IServiceCollection)`.
- `FakeClock` and `CapturingLoggerProvider` already exist (T2).

**Out:** parsing and HTTP (T6). The `ValidationFailed` log is written by the Api (code-layout §5).

## Implementation notes

`CreateAsync(command, ct)` follows `architecture.md` §3.1:
1. `fingerprint = RequestFingerprint.Compute(...)`.
2. `stored = reader.FindByIdempotencyKeyAsync(key, ct)`. If found, return `Created(stored)` when the
   fingerprints are equal (`CryptographicOperations.FixedTimeEquals` or `SequenceEqual`), otherwise
   `KeyReused`. Log `Replayed` / `KeyReused` with `LockWaitMs = 0`. **No reference data or clock is
   read before this step.**
3. `refs = referenceData.LoadAsync(command, ct)`. Resolve the zone with
   `TimeZoneInfo.FindSystemTimeZoneById(refs.Dealership.TimeZoneId)` when the dealership is known.
   If both the dealership and the service type are known, compute the interval and load
   `GetOpeningHoursAsync(dealershipId, OpeningHoursRule.LocalIsoDayOfWeek(interval.StartUtc, zone), ct)`.
4. `rules = BookingRules.Evaluate(inputs, timeProvider.GetUtcNow())`. If any rule fails, return
   `Rejected(rules)` and log `Rejected`.
5. `resources = referenceData.LoadResourcesAsync(dealershipId, serviceTypeId, ct)`.
6. `result = bookingTransaction.ExecuteAsync(new BookingTransactionRequest(..., Guid.CreateVersion7()))`.
   No token is passed; the port has none (contract §4).
7. Map `Confirmed` / `Replayed` → `Created`, `KeyReused` → `KeyReused`, `Unavailable` →
   `Unavailable`, `Busy` → `Busy`, and log each with `LockWaitMs`.
8. On an exception from steps 3–6: log outcome `Error` at Error level with whatever fields are known,
   then rethrow (code-layout §4).

**`BookingLog`** is a `[LoggerMessage(EventId = 1000, EventName = "BookingOutcome")]` source-generated
method with the code-layout §5 properties. `Reasons` is `string.Join(",", codes.Select(ToCode))`.

## Workflow

```mermaid
flowchart TD
  s([CreateAsync]) --> f[fingerprint]
  f --> r{stored for key?}
  r -- same fingerprint --> c1[Created original, log Replayed]
  r -- different --> k1[KeyReused, log KeyReused]
  r -- none --> ref[load reference data + opening hours for local ISO day]
  ref --> ev{BookingRules.Evaluate with clock now}
  ev -- failures --> rej[Rejected all rules, log Rejected]
  ev -- pass --> res[load bays + qualified technicians]
  res --> tx[IBookingTransaction.ExecuteAsync, no token]
  tx --> m{result}
  m -- Confirmed/Replayed --> c2[Created, log with bay/tech/lock wait]
  m -- KeyReused --> k2[KeyReused]
  m -- Unavailable --> u[Unavailable reasons]
  m -- Busy --> b[Busy]
  tx -- exception --> e[log Error, rethrow]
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
5. Exactly one `BookingOutcome` event per call, with the code-layout §5 properties. `Reasons` uses
   contract codes. No property other than the listed ones; no names or free text from the request.
   (V-43, NFR-7, AGENTS.md §6)
6. The new appointment ID is a UUID version 7. (data-model §1)
7. An exception from a port is logged as outcome `Error` and rethrown unchanged. (AGENTS.md §6: no
   swallowing)

## Test cases

All are `Category=Unit`, with hand-written fakes for the three ports (no mocking library), the
`FakeClock` baseline from the [shared conventions](README.md#shared-test-conventions) and the
`CapturingLoggerProvider`.

| ID | Given / When / Then | Traces to | Fails without this change because |
|---|---|---|---|
| T5-01 | Valid command, nothing stored, refs valid → `Created`; fake transaction received the interval `[09:00Z,10:00Z)`, fingerprint = `RequestFingerprint.Compute(...)`, resources from the fake | AC 1 | — |
| T5-02 | Key stored with the same fingerprint → `Created(stored)`; `LoadAsync`, `GetOpeningHoursAsync` and the transaction never called (counters on the fakes); `FakeClock.UtcNowCalls == 0` | AC 1 | Replay after rules |
| T5-03 | Key stored with a different fingerprint → `KeyReused`; no transaction | AC 1, NFR-3 | — |
| T5-04 | Clock 13:59, book 14:00 → `Created`; fake reader now returns that booking; clock 14:01, same command → `Created`, same appointment ID | AC 2, V-03 | Time rules before replay |
| T5-05 | Unknown service type + start in past → `Rejected[ServiceTypeNotFound, StartInPast]`; `LoadResourcesAsync` and the transaction not called; `GetOpeningHoursAsync` not called | AC 3 | Availability evaluated after a rule failure |
| T5-06 | Start 2026-06-06T23:30Z (Sunday 00:30 BST) at D1 → `GetOpeningHoursAsync(D1, 7)` called | AC 1, data-model §9 | UTC day used |
| T5-07 | Theory: transaction returns each `BookingTransactionResult` subtype → the matching `BookingOutcome` | AC 1 | — |
| T5-08 | Transaction throws `InvalidOperationException` → same exception propagates; one Error-level event with `Outcome=Error` | AC 7 | Swallowed or double-logged |
| T5-09 | Fake transaction cancels the request's `CancellationTokenSource` while executing → outcome still `Created`; no `OperationCanceledException` | AC 4, RF-5 | Token threaded into the transaction |
| T5-10 | For each outcome (Confirmed, Replayed, KeyReused, Rejected, Unavailable, Busy, Error) → exactly one event, `EventId 1000`; expected `Outcome`; `Reasons` e.g. `SERVICE_TYPE_NOT_FOUND,START_IN_PAST`; `ServiceBayId`/`TechnicianId` only when confirmed or replayed; `LockWaitMs` equals the fake's value | AC 5, V-43 | Missing fields |
| T5-11 | Captured state keys ⊆ {`Outcome`, `IdempotencyKey`, `DealershipId`, `ServiceTypeId`, `StartAtUtc`, `EndAtUtc`, `Reasons`, `ServiceBayId`, `TechnicianId`, `LockWaitMs`, `{OriginalFormat}`} | AC 5 | Extra or personal fields |
| T5-12 | `AppointmentQueries.GetAsync`: found → view; unknown → `null` | FR-5 | — |
| T5-13 | `BookingTransactionRequest.NewAppointmentId.Version == 7` | AC 6 | `Guid.NewGuid()` used |

## Steps

- [ ] Write the port fakes in `Application.Tests/Fakes/`.
- [ ] Write T5-01 to T5-07 and T5-13, run (fail), implement `BookingService` and the outcome types, run (pass).
- [ ] Write T5-08 to T5-11, run (fail), implement `BookingLog` and the error path, run (pass).
- [ ] Write T5-12, implement `AppointmentQueries`, run (pass).
- [ ] Mutation check: move the replay lookup after `BookingRules.Evaluate`, and T5-02 and T5-04 fail. Revert.
- [ ] Run `VERIFY_SKIP_INTEGRATION=1 scripts/verify.sh`, then the full run: exit 0.
- [ ] Commit: `USC: T5 application booking orchestration`.

## How to test

```bash
dotnet test tests/Keyloop.Scheduler.Application.Tests     # no Docker needed
```

Expected: all T5 tests pass. T5-10's output shows one captured event per outcome.

## Definition of done

- [ ] AC 1–7 hold; T5-01 to T5-13 pass; mutation check recorded.
- [ ] `project-code-review` in a fresh subagent (diff + architecture §3.1, §7 + contract §2.3, §4 + code-layout §3.2, §5) → no blocking findings.
- [ ] AGENTS.md §8 report.
