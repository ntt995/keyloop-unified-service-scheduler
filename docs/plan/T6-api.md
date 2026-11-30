# T6 — Api: endpoints, parser, Problem Details, startup checks

- **Status:** Implemented and independently reviewed; accepted by the human (2026-11-30). See
  [Implementation record](#implementation-record) ·
  **Depends on:** T5 · **Touches:** `src/Keyloop.Scheduler.Api`, `tests/Keyloop.Scheduler.Api.Tests`
- **Open point from the T5 review (settled):** the exception handler "logs once, then writes `500`",
  and the problem response survives a logger that throws (code-layout §4).
- **Design refs:** [`api-contract.md`](../design/api-contract.md) (all of it; it is the reference for
  behaviour); ADR [0003](../adr/0003-http-json-api-with-idempotency-keys.md),
  [0007](../adr/0007-data-access-dapper-dbup-migration-job.md) rule 2a;
  [`data-model.md`](../design/data-model.md) §9, §10.2, §12; [`code-layout.md`](../design/code-layout.md)
  §3.4, §4, §5; [`requirements.md`](../design/requirements.md) §4 (acceptance examples)

## Goal and why

This turns the outcomes into the exact HTTP the contract promises. It's the first ticket where the
acceptance examples run end to end, against real PostgreSQL. The request is parsed by hand so that
every field error is collected and nothing is read as server-local time (contract §2.2, A-9). All
errors go through one writer so none can leak internals (NFR-6).

## Scope

**In:**
- `Program.cs` (composition root), `HttpOptions`, `StartupValidation` and a `TimeZoneStartupCheck`
  hosted service.
- Request-timeouts middleware.
- `ProblemCatalogue`, `ProblemWriter` and `KeyloopProblem`; the exception handler; 404/405 as problems.
- `CreateAppointmentParser` and `IdempotencyKeyParser`.
- `AppointmentEndpoints`, `CreateAppointmentRequest` and `AppointmentResponse`.
- The outcome log adapter: `LoggingBookingOutcomeSink : IBookingOutcomeSink` and `BookingLog`
  (code-layout §3.4, §5). It is the only writer of the `BookingOutcome` event, for T5's outcomes and
  for the Api's own `ValidationFailed`.
- In Api.Tests: `KeyloopApiFactory` (WebApplicationFactory over `PostgresFixture`, `FakeClock`,
  `CapturingLoggerProvider`).

**Out:** OpenAPI metadata and packages (T7); parallel bursts and the contention suite (T8).

## Implementation notes

- **Composition:**
  - `AddPersistence(options)`. The Api binds the `Persistence` section to `PersistenceOptions`;
    `AddPersistence` checks it and throws (code-layout §3.3, revised in T4).
  - T5 already registers `BookingService` and `AppointmentQueries` as factories (there is no
    `AddApplication`, code-layout §2). Once every dependency is registered, make them
    `AddSingleton<BookingService>()` and `AddSingleton<AppointmentQueries>()`, so that start-up
    checks them, and replace T5-23, which expects a start without ports.
  - `TimeProvider.System` as a singleton.
  - `IBookingOutcomeSink` → `LoggingBookingOutcomeSink` as a singleton. `BookingService` (T5)
    can't be resolved without it.
  - `HttpOptions` with `ValidateOnStart`, plus a validator calling
    `StartupValidation.ValidateTimeouts` (lock < command < HTTP, ADR 0007 rule 2a).
  - `TimeZoneStartupCheck : IHostedService` calls `ValidateTimeZonesAsync`, which throws on the first
    zone that doesn't resolve, naming the dealership ID (data-model §9).
  - Both the hosted service and `AddPersistence` are **not registered** when
    `Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider"` (ADR 0008 rule 3). That
    branch is added in T7 but designed here: put the registration in one method so T7 adds one `if`.
- **Request timeouts:** `AddRequestTimeouts` with a default policy of `HttpOptions.RequestTimeoutSeconds`.
  The timeout response is written by `ProblemWriter` as `500 INTERNAL_ERROR`, not the default `504`
  (contract §4).
- **Client-only token** (code-layout §3.2): the timeout middleware makes `RequestAborted` fire on a
  timeout too. So a middleware **before** `UseRequestTimeouts` saves the original
  `ctx.RequestAborted` for the request, and the POST handler passes it to `CreateAsync` as
  `clientAborted`. A T5 probe on SDK 10.0.201 (2026-11-30) showed that the saved token stays clear
  on a server timeout and fires on a client disconnect. `UseRequestTimeouts` goes after
  `UseRouting`.
- **Errors:**
  - `UseExceptionHandler` → `ProblemWriter` `INTERNAL_ERROR`. The detail is generic; the exception is
    logged at Error level with the trace ID.
  - `AddProblemDetails(o => o.CustomizeProblemDetails = add traceId)` plus `UseStatusCodePages`, so
    the framework's 404/405 are Problem Details with `traceId` and no `code` (contract §1).
  - A framework-produced **415** (routing rejects the content type once T7 adds `Accepts<…>`
    metadata) is rewritten in the status-code-pages handler through `ProblemWriter` as
    `415 UNSUPPORTED_MEDIA_TYPE`. Both the handler's own check and the routing path then give the
    contract shape. (**AI call**: it keeps T7's `Accepts` metadata without depending on whether
    routing short-circuits; T6-13 tests it, and it's re-run after T7.)
  - **Test isolation:** `[assembly: Parallelization(Mode = ParallelMode.None)]` (`Xunit.v3`,
    `Xunit.Sdk`) in `Api.Tests` (ADR 0009 rule 3). The rule's literal form,
    `CollectionBehavior(DisableTestParallelization = true)`, is a CS0619 compile error on xunit.v3
    4.0.3. The intent is unchanged: integration assemblies run one test at a time. Each test calls
    `fixture.ResetAsync()` and sets the clock in its arrange step.
- **`traceId`:** `Activity.Current?.Id ?? HttpContext.TraceIdentifier`. A test pins the format
  (V-45).
- **Outcome log adapter** (code-layout §5): `LoggingBookingOutcomeSink.Record(facts)` makes exactly
  one `BookingLog` call. `BookingLog` is a
  `[LoggerMessage(EventId = 1000, EventName = "BookingOutcome")]` source-generated method with the
  §5 properties. The level is Error for outcome `Error` and Information otherwise. `Reasons` is
  `string.Join(",", facts.Reasons)`, and `LockWaitMs` comes from `facts.LockWait` in milliseconds,
  or is `null`, never 0, when `LockWait` is `null`. The trace ID is not a property; it comes
  from the logging scope (`Activity.Current`) of the request that called `Record`. `Cancelled` is an
  Information event, like every outcome except `Error`.
- **POST handler:**
  1. `HasJsonContentType()`, else `415`.
  2. Read the body (`[RequestSizeLimit(16384)]`; over that, the framework's `413`, contract §1).
  3. `CreateAppointmentParser.Parse(body, header)`. If invalid → `400 VALIDATION_FAILED`, and
     record `ValidationFailed` through `IBookingOutcomeSink` (unparsed facts `null`, no reasons,
     `LockWait` zero). `BookingService` guards only its own `Record` call, so this one needs the same
     guard: a sink that throws leaves the `400` unchanged and is reported to standard error.
  4. `BookingService.CreateAsync(command, ctx.RequestAborted, clientAborted)`.
  5. Map the outcome with a single `switch`:
     - `Created` → `201` with `Location: /appointments/{id}`;
     - `KeyReused` → `422 IDEMPOTENCY_KEY_REUSED` `[{IDEMPOTENCY_KEY_REUSED, Idempotency-Key}]`;
     - `Rejected` → `422 BOOKING_REJECTED`, with an entry per rule and its field (contract §5.1);
     - `Unavailable` → `409 SLOT_UNAVAILABLE`;
     - `Busy` → `503 BUSY` with `Retry-After: 1`.
- **GET handler:** parse `{id}` as a string with `Guid.TryParse`, not a route constraint, so a
  malformed ID gives `400 [INVALID_UUID, id]` rather than `404`.
- **Parser** (`Utf8JsonReader`, one pass):
  - the root must be an object, else `INVALID_JSON`;
  - collect `UNKNOWN_PROPERTY` (name cut to 64 characters). Order: `UNKNOWN_PROPERTY` keeps its
    catalogue position (second, after `INVALID_JSON`). Inside that group, entries follow body order.
    (contract §5.1);
  - **duplicate property → `INVALID_JSON`** (RF-3, contract §2.2);
  - `null` or missing → `REQUIRED`; a non-string or unparseable UUID → `INVALID_UUID`;
  - `startAt`: a `DateTimeOffset.TryParseExact` against RFC 3339 patterns that **require** `Z` or
    `±hh:mm`, else `INVALID_DATE_TIME`. Then `Second == 0 && Ticks % TimeSpan.TicksPerSecond == 0`,
    else `START_NOT_WHOLE_MINUTE`;
  - the key: `IdempotencyKeyParser`. Missing → `REQUIRED` (field `Idempotency-Key`), bad →
    `INVALID_IDEMPOTENCY_KEY`;
  - sort per contract §5.1.
- **Response formatting:** IDs `ToString("D")` (lower case); times
  `ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)` (contract §1).
- **`KeyloopApiFactory`:**
  - `ConfigureWebHost` sets `Persistence:ConnectionString` = fixture app connection,
    `Persistence:LockTimeoutMs` (default 3000);
  - replaces `TimeProvider` with a shared `FakeClock` at the baseline;
  - adds `CapturingLoggerProvider`;
  - `WithSettings(params (string key, string value)[])` for per-test overrides;
  - every error assertion goes through `ProblemAssert.IsProblem(response, status, code, errors)`,
    which also runs the no-leak check (T6-14) on that body. So every error response in the suite is
    checked as it's produced; no "run last" ordering is needed.

## Workflow

```mermaid
sequenceDiagram
  autonumber
  participant C as Client
  participant E as POST /appointments
  participant P as CreateAppointmentParser
  participant S as BookingService (T5)
  participant W as ProblemWriter
  C->>E: JSON body + Idempotency-Key
  E->>E: Content-Type JSON? (else 415 via W)
  E->>P: Parse(body, header)
  alt invalid
    P-->>E: Invalid(field errors, sorted)
    E->>W: 400 VALIDATION_FAILED (+ sink.Record ValidationFailed)
  else ok
    P-->>E: Ok(command)
    E->>S: CreateAsync(command, RequestAborted, clientAborted)
    S-->>E: BookingOutcome
    alt Created
      E-->>C: 201 + Location + AppointmentResponse
    else KeyReused / Rejected
      E->>W: 422 IDEMPOTENCY_KEY_REUSED / BOOKING_REJECTED
    else Unavailable
      E->>W: 409 SLOT_UNAVAILABLE
    else Busy
      E->>W: 503 BUSY + Retry-After: 1
    end
  end
  Note over E,W: any exception → exception handler → W: 500 INTERNAL_ERROR (traceId, no internals)
```

## Acceptance criteria

1. AC-1 to AC-6 and AC-8 to AC-13 return exactly the responses in contract §9, with the seed data.
   (V-01, V-02, V-30)
2. Every row of contract §4 has a test asserting the status, `code`, `errors` (codes, fields,
   order), `type` and `title`, plus `Location` on `201` and `Retry-After: 1` on `503`. (V-35)
3. Every contract §2.2 validation rule is enforced. A `startAt` without an offset is `400`, never
   read as local time. (V-36, V-44)
4. Stage 3 lists every checkable rule and never reports availability. (V-37)
5. A replay with an equivalent `+01:00` start returns the original `201`. A retry after the start
   time returns the original. (V-03, V-38)
6. A start equal to the clock's now is accepted. (V-39)
7. Every error body:
   - is `application/problem+json` and has `traceId` in W3C format;
   - has a `traceId` equal to the trace ID on that request's log entries;
   - contains no SQL, constraint name, exception type or stack frame.

   (V-05, V-40, V-45, NFR-6, NFR-7)
8. The API refuses to start when the lock timeout is missing or zero, when lock ≥ command, or when
   command ≥ HTTP, and when a dealership's zone doesn't resolve. (V-14, V-27)
9. Missing lock row end to end:
   - `500 INTERNAL_ERROR` with no internals;
   - no idle-in-transaction session;
   - the next D1 booking returns `201`;
   - zero rows;
   - an Error log names the dealership.

   (V-28)
10. The HTTP request timeout produces `500 INTERNAL_ERROR` as Problem Details, not `504`. (contract §4)
11. The outcome log adapter writes exactly one `BookingOutcome` event per `Record` call:
    - `EventId 1000`, with the code-layout §5 property names and values;
    - `Reasons` comma-joined and `LockWaitMs` from `LockWait`;
    - level Error for outcome `Error`, Information otherwise;
    - the trace ID of the request that recorded it.

    `ValidationFailed` goes through `IBookingOutcomeSink`, so there is one event path. (V-43, NFR-7)
12. A client disconnect during a read is recorded as `Cancelled`; the request timeout is recorded as
    `Error`. (code-layout §4)
13. A failing sink doesn't change the response to an invalid request. (code-layout §4)

## Test cases

The parser tests (T6-01 to T6-10, T6-15) and the adapter tests (T6-40 to T6-43) are `Category=Unit`.
The rest are `Category=Integration` through `KeyloopApiFactory`. Times are on 2027-01-11, in UTC (=
London local, per the [test conventions](README.md#shared-test-conventions)). Extra vehicles come
from `TestData.AddCustomerWithVehicleAsync`.

**Parser and key**

| ID | Given / When / Then | Traces to | Fails without because |
|---|---|---|---|
| T6-01 | Valid body + bare key → `Ok`; key normalised to lower case; `startAt` `10:00+01:00` → `09:00Z` | AC 3 | — |
| T6-02 | Each required field missing, and the key header missing → `REQUIRED` with its field (`Idempotency-Key` for the header) | AC 3 | — |
| T6-03 | Each ID `"abc"` or `123` → `INVALID_UUID` with its field | AC 3 | — |
| T6-04 | `startAt` `2027-01-11T09:00:00` (no offset), `2027-01-11`, `"tomorrow"` → `INVALID_DATE_TIME` | AC 3, V-44 | Default binding reads local time |
| T6-05 | `09:00:30Z`, `09:00:00.5Z` → `START_NOT_WHOLE_MINUTE` | AC 3 | — |
| T6-06 | Extra property `"notes"` → `UNKNOWN_PROPERTY` `field = "notes"`; a 100-character name → cut to 64 | AC 3 | Unknown properties ignored |
| T6-07 | Body `[]`, `"x"`, `{`, empty → `INVALID_JSON` with no field | AC 3 | — |
| T6-08 | Key `"8E03978E-40D5-43E8-BC93-6894A57F9324"` (quoted), bare, upper case → OK and equal after normalising; `abc`, `"abc"`, `"8e03…` (unbalanced) → `INVALID_IDEMPOTENCY_KEY` | AC 3, contract §2.1 | — |
| T6-09 | Several errors at once (missing `customerId`, bad `vehicleId`, bad `startAt`, unknown `zzz`, `aaa`, missing key) → order per contract §5.1: codes by catalogue, then by field order, unknown properties last in body order | AC 3, contract §5.1 | Unsorted errors |
| T6-10 | `"customerId": null` → `REQUIRED` (contract §2.2) | AC 3 | — |
| T6-15 | `"vehicleId"` twice → `INVALID_JSON` (contract §2.2, RF-3) | RF-3 | Last value silently wins |

**Problems, startup and timeouts**

| ID | Given / When / Then | Traces to | Fails without because |
|---|---|---|---|
| T6-11 | Every error response in T6-13 to T6-39 → `Content-Type: application/problem+json`; `type`/`title`/`status` from contract §5.2; `errors` present; `traceId` matches `^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$` and equals the `TraceId` of that request's captured logs. A `400` writes one `ValidationFailed` outcome event | AC 7, V-45, V-43 | Several error paths |
| T6-12 | `GET /nope` → `404`; `DELETE /appointments/{id}` → `405`; both Problem Details with `traceId`, no `code` | contract §1 | Bare framework errors |
| T6-13 | POST with `Content-Type: text/plain` → `415 UNSUPPORTED_MEDIA_TYPE` | AC 2 | — |
| T6-14 | **No leaks:** `ProblemAssert` checks every error body in the suite for none of: `SELECT`, `INSERT`, `_no_overlap`, `_fk`, `_uq`, `_ck`, `Exception`, `Npgsql`, `   at `, and internal identifiers (`scheduler.`, `scheduler_app`, `scheduler_owner`, `idempotency_key`, `request_fingerprint`, `dealership_booking_lock`). Plus a dedicated theory over one request per error status, including the forced `500`s | AC 7, V-05, V-40 | Exception or SQL text in `detail` |
| T6-16 | Factory with `LockTimeoutMs` absent / `0` / `10000` (= command), or `Http:RequestTimeoutSeconds=5` (< command 10) → host start throws `OptionsValidationException` | AC 8, V-14 | Optional or unordered timeouts |
| T6-17 | Isolated DB where one dealership's `time_zone = 'Mars/Olympus'` → host start fails; the message contains that dealership's ID | AC 8, V-27 | Bad zone misjudges hours at runtime |
| T6-18 | `Persistence:LockTimeoutMs=500`, `Persistence:CommandTimeoutSeconds=1`, `Http:RequestTimeoutSeconds=2` (order holds), fake `IReferenceDataReader` that waits 5 s on its token → `500 INTERNAL_ERROR` problem after about 2 s, not `504`; one outcome event, `Outcome=Error` | AC 10, AC 12 | Default timeout response; a server timeout recorded as `Cancelled` |
| T6-45 | Same fake reader, default timeouts; the client cancels the POST while the read waits → one outcome event, `Outcome=Cancelled`, Information | AC 12 | No client-only token passed as `clientAborted` |
| T6-46 | An invalid POST with a sink that throws → still `400 VALIDATION_FAILED`; standard error names the failure | AC 13 | The sink's exception turns the `400` into a `500` |

**Acceptance examples and contract §4 rows**

| ID | Given / When / Then | Traces to | Fails without because |
|---|---|---|---|
| T6-19 | **AC-1:** nothing booked; Oil Change D1 09:00 → `201`; `Location: /appointments/{id}`; body = contract §3.2 with B1, T1, `09:00:00Z`–`10:00:00Z`, `Confirmed`, lower-case IDs | AC 1, V-30 | — |
| T6-20 | **AC-2:** after T6-19, Oil 10:00 (another vehicle) → `201`, B1/T1 | AC 1 | — |
| T6-21 | Brake 16:00 → `201`; Oil 17:01 → `422 [OUTSIDE_OPENING_HOURS, startAt]`; **AC-11** Brake 17:00 → same; Sunday **2027-01-17** 09:00 (future, so only the opening-hours rule fails) → same | AC 1, RF-1, V-31 | — |
| T6-22 | **AC-3:** Oil 09:00 (V-a) booked; Oil 09:30 (V-b) → `201` B2/T2 | AC 1, V-30 | — |
| T6-23 | **AC-4:** Oil 09:00 twice (V-a, V-b → B1/T1, B2/T2); Oil 09:30 (V-c) → `409 SLOT_UNAVAILABLE [NO_BAY_AVAILABLE]`; row count unchanged | AC 1, 2 | — |
| T6-24 | **AC-5:** Brake 09:00 (V-a) → T1 on B1; Brake 09:00 (V-b) → `409 [NO_QUALIFIED_TECHNICIAN_AVAILABLE]` | AC 1, 2 | — |
| T6-25 | **AC-6:** arranged by `TestData` as the owner: B1+T2 10–11, B2+T3 09–10 and 10–11; Brake 09:00 → `409 [NO_BAY_AVAILABLE]` | AC 1 | Point-in-time check |
| T6-26 | **AC-9:** V1 Oil 09:00; V1 Oil 09:30 → `409 [VEHICLE_ALREADY_BOOKED, vehicleId]` | AC 1, 2 | — |
| T6-27 | **AC-10:** unknown dealership → `422 BOOKING_REJECTED [DEALERSHIP_NOT_FOUND, dealershipId]`; clock set to 10:00Z, `startAt` 09:00Z (inside opening hours, so only the past rule fails) → `[START_IN_PAST, startAt]`; C1 + V2 → `[VEHICLE_NOT_OWNED_BY_CUSTOMER, vehicleId]` | AC 1, 2 | — |
| T6-28 | Unknown service type + past → `[SERVICE_TYPE_NOT_FOUND, START_IN_PAST]`, no opening-hours entry. Slot full + past start → `422`, never `409` | AC 4, V-37 | Availability checked first |
| T6-29 | **AC-12:** `GET` the T6-19 ID → `200`, body equal to the `201` body; `GET /appointments/xyz` → `400 [INVALID_UUID, id]`; unknown UUID → `404 APPOINTMENT_NOT_FOUND` | AC 1, 2 | — |
| T6-30 | **AC-8:** same key + payload → `201`, same body and `Location`, one row; same key with `startAt` `10:00+01:00` (= 09:00Z) → same `201` (RF-2, V-38); same key, other vehicle → `422 IDEMPOTENCY_KEY_REUSED [IDEMPOTENCY_KEY_REUSED, Idempotency-Key]` | AC 1, 5 | Fingerprint over raw text |
| T6-31 | Clock 13:59, book 14:00 → `201`; clock 14:01, same request → `201`, same body | AC 5, V-03 | Time rules before replay |
| T6-32 | **AC-13:** slot full; key K → `409 [NO_BAY_AVAILABLE]`; retry K → same `409`; no row with K (owner query) | AC 1 | Rejections stored with K |
| T6-33 | Clock exactly 09:00:00Z; book 09:00Z → `201` | AC 6, V-39 | `<=` past check |
| T6-34 | `LockTimeoutMs=500`; test holds D1's lock row; POST → `503 BUSY`, `Retry-After: 1`, after 500–1500 ms; no row; outcome log `Busy` with `LockWaitMs ≥ 500` | AC 2 | Busy mapped to 500 |
| T6-35 | Owner holds an uncommitted V1 insert at D2 (T4-14 pattern); POST V1 at D1 → wait until blocked → commit → `409 [VEHICLE_ALREADY_BOOKED]` | AC 2 | — |
| T6-36 | Owner holds an uncommitted key-K insert at D2 (T4-15 pattern); POST K at D1 → `422 IDEMPOTENCY_KEY_REUSED` | AC 2 | — |
| T6-37 | Bay overlap bypassing the lock (T4-13 pattern) → `500 INTERNAL_ERROR`; T6-14 no-leak applies | AC 2, 7 | Bug leaks as 409 |
| T6-38 | **Missing lock row** (isolated DB, D9 without a lock row) → `500 INTERNAL_ERROR`, no leak; `PgActivity.CountIdleInTransactionAsync` = 0; then a D1 booking → `201`; 0 rows for D9 and the key; exactly one Persistence-category Error log containing D9's ID (code-layout §4), plus the `BookingOutcome` event with `Outcome=Error` | AC 9, V-28 | `ExecuteAsync` lock → unlocked insert |
| T6-39 | Representative `400`s over HTTP (no offset, `09:00:30Z`, unknown property, missing key) → full body: `type /problems/validation-failed`, `title`, `errors` with fields | AC 2, 3 | — |

**Outcome log adapter**

T6-40 to T6-43 build `LoggingBookingOutcomeSink` over a `LoggerFactory` with
`CapturingLoggerProvider`, with no host. T6-44 runs through `KeyloopApiFactory`.

| ID | Given / When / Then | Traces to | Fails without because |
|---|---|---|---|
| T6-40 | Theory over every `BookingOutcomeKind`: one `Record` call → exactly one captured entry; `EventId` 1000, name `BookingOutcome`; `Outcome` = the kind's name; level Error for `Error`, Information for the other eight | AC 11, V-43 | Wrong level, or no event per call |
| T6-41 | Facts with every field set → `IdempotencyKey`, `DealershipId`, `ServiceTypeId`, `StartAtUtc`, `EndAtUtc`, `ServiceBayId`, `TechnicianId` equal the facts; `Reasons` [`SERVICE_TYPE_NOT_FOUND`, `START_IN_PAST`] → `SERVICE_TYPE_NOT_FOUND,START_IN_PAST`, empty → empty string; `LockWait` 1234 ms → `LockWaitMs` 1234, zero → 0, `null` → `null` | AC 11, V-43 | Wrong mapping or names |
| T6-42 | Captured state keys ⊆ {`Outcome`, `IdempotencyKey`, `DealershipId`, `ServiceTypeId`, `StartAtUtc`, `EndAtUtc`, `Reasons`, `ServiceBayId`, `TechnicianId`, `LockWaitMs`, `{OriginalFormat}`}; `ValidationFailed` facts with every nullable field `null` → one event, those properties empty, no exception | AC 11, AGENTS.md §6 | Extra or personal fields; crash on a `400` |
| T6-43 | `Record` called inside an `Activity` started by the test → the captured `TraceId` equals that activity's trace ID; no `TraceId` key in the state | AC 11, NFR-7 | Trace ID missing or written as a property |
| T6-44 | AC-1 POST with a `traceparent` header → exactly one `EventId 1000` entry for the request: `Outcome=Confirmed`, `ServiceBayId` B1, `TechnicianId` T1, `LockWaitMs` ≥ 0, `TraceId` carrying the header's trace ID. A POST with no key header → `400` and exactly one entry, `Outcome=ValidationFailed` | AC 11, V-43 | Adapter not registered; `ValidationFailed` bypasses the sink |

## Steps

- [x] **Parser:** write T6-01 to T6-10 and T6-15, run (fail), implement both parsers, run (pass). Commit `USC: T6a request parser`.
- [x] **Outcome log adapter:** write T6-40 to T6-43, run (fail), implement `BookingLog` and `LoggingBookingOutcomeSink`, register it, run (pass). Commit `USC: T6b outcome log adapter`.
- [x] **Problems:** write `ProblemCatalogue`, `KeyloopProblem` and `ProblemWriter`; the exception handler and status-code pages; T6-11 to T6-13. Commit `USC: T6c problem details`.
- [x] **Startup:** write T6-16 to T6-18, T6-45 and T6-46, run (fail), implement options validation, `TimeZoneStartupCheck` and request timeouts, run (pass). Commit `USC: T6d startup checks and timeouts`.
- [x] **Endpoints and acceptance:** write `KeyloopApiFactory`; write T6-19 to T6-39 and T6-44, run (fail), implement `AppointmentEndpoints` and the response mapping, run (pass). Commit `USC: T6e endpoints and acceptance tests`.
- [x] Run `scripts/verify.sh`: exit 0.
- [x] Settle the contract assumptions: record the observed `traceId` format (V-45) and the no-offset parse result (V-44) in the report.

## How to test

```bash
dotnet test tests/Keyloop.Scheduler.Api.Tests                                   # Docker running
dotnet test tests/Keyloop.Scheduler.Api.Tests -- --filter-trait "Category=Unit"   # parser and adapter

# manual, against the Compose stack (after `docker compose up -d --build`)
curl -s -i -X POST http://localhost:8080/appointments \
  -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $(uuidgen)" \
  -d '{"customerId":"00000000-0000-7000-8000-000000000c01","vehicleId":"00000000-0000-7000-8000-000000000e01",
       "serviceTypeId":"00000000-0000-7000-8000-0000000005e1","dealershipId":"00000000-0000-7000-8000-000000000d01",
       "startAt":"<a future Monday>T09:00:00Z"}'
```

Expected manual result: `HTTP/1.1 201 Created`, a `Location` header, and a body with `"serviceBay":{"code":"B1"…}`.
Repeat with the same key and you get the same body. Send `"startAt":"…T09:00:00"` and you get `400`
with `INVALID_DATE_TIME`.

## Definition of done

- [x] AC 1–13 hold; T6-01 to T6-46 pass; coverage table below.
- [x] `project-code-review` in a fresh subagent (diff + api-contract + ADR 0003/0007 + data-model §12 + code-layout §5) → no blocking findings.
- [x] AGENTS.md §8 report (given to the human with the completion report), including the remaining AI call for the human to confirm: the framework `415` rewritten to the contract shape.

## Implementation record

`scripts/verify.sh` on 2026-11-30: 523 tests, none failed or skipped. After the PR #9 review added
one test (below): 524, none failed or skipped.

### Contract §4 rows → tests

| Contract §4 row | Tests |
|---|---|
| Confirmed → `201` | T6-19, T6-20, T6-22 |
| Replay → `201` | T6-30, T6-31 |
| Missing or malformed field or header → `400` | T6-01 to T6-10, T6-15, T6-39, T6-44 |
| Wrong `Content-Type` → `415` | T6-13; the routing path in `ProblemPipelineTests` |
| Key used with a different request → `422` | T6-30 (replay lookup), T6-36 (`23505`) |
| Unknown reference, ownership, past, opening hours → `422` | T6-21, T6-27, T6-28 |
| No bay, no technician, vehicle booked → `409` | T6-23 to T6-26, T6-32 |
| `23P01` vehicle, key not stored → `409` | T6-35 |
| Lock timeout → `503` + `Retry-After: 1` | T6-34 |
| Bug, missing lock row, timeout, unexpected → `500` | T6-14, T6-18, T6-37, T6-38; `Timeout__FiresWhileTheTransactionRuns…`, `Timeout__TheBookingCommitsAfterTheRequestLimit…` |
| Fetch: `200` / `400` / `404` | T6-29 |
| `404` / `405` / `413` without `code` (contract §1) | T6-12; `Book__BodyOver16Kilobytes…` (real Kestrel) |

"Datastore down" in the `500` row has no test of its own. The review checked it by hand with
PostgreSQL stopped under Compose.

### Where the implementation differs from this ticket

- **`startAt`:** `TryParseExact` alone also accepted `+0100`, `+1:00` and a point with no digits, so
  an RFC 3339 shape check runs first. UUIDs must be written 8-4-4-4-12, on every input.
- **Timeouts:** checked at composition, with no `ValidateOnStart`. `AddPersistence` throws on a bad
  lock timeout while registering, before a start-up validator could run.
- **A booking that outlives the request timeout** is answered `500`. A retry returns what was stored.
- **Log:** JSON console with scopes, so lines carry the trace ID. `StartAtUtc` and `EndAtUtc` are
  text in the contract format (found in review), so T6-41 compares text.
- **Test placement:** `KeyloopApiFactory` was written in the startup step. T6-18, T6-45 and T6-46
  need the endpoints, so they were written in the last step.
- **T5-23** is replaced by two composition tests: the real registrations start in Development, and a
  missing sink stops start-up.
- **Added after the PR #9 review:** nothing tested a booking that commits after its request timed
  out. `Timeout__TheBookingCommitsAfterTheRequestLimit…` runs the real transaction only once the
  timeout has fired: the client gets `500`, and a retry with the same key gets the stored booking.
  The app code didn't need a change.

### Contract assumptions

- **V-44:** with `TZ=America/New_York`, default `System.Text.Json` binding read
  `2027-07-11T09:00:00` as `-04:00`. The parser rejects it (T6-04).
- **V-45:** `traceId` is `00-<32 hex>-<16 hex>-<2 hex>`, from the framework's problems and the API's.

### Deferred review nits

1. Restoring the client token in the timeout writer has no test that fails without it: the `500`
   body is small enough to arrive either way.
2. `HasJsonContentType()` also accepts `+json` types and `charset=utf-16`. The contract says
   `application/json`. Settle it before T7 adds `Accepts<…>`.
3. Contract §1 doesn't say that other framework refusals (such as Kestrel's `400` or `408`) keep
   their status with no `code`.
4. For T7: its text still mentions `ValidateOnStart`. Skipping `AddDatabase` in Development would
   also fail ValidateOnBuild, because the Application services need the ports.
5. T6-34 and T6-18 assert elapsed time and could fail on a loaded machine.
