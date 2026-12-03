# Detailed Design: Code Layout and Interfaces

- **Status:** Accepted (2026-11-29). Amended 2026-12-02: `InsertErrorMapper` and `InsertErrorKind`
  rows (human-approved; ADR 0011). Amended 2026-12-03:
  `BookingRuleCode.StartTooFarAhead` and `BookingRules.BookingHorizonMonths` (human-approved; requirements A-12)
- **Date:** 2026-11-29
- **Depends on:** [`architecture.md`](architecture.md), [`data-model.md`](data-model.md),
  [`api-contract.md`](api-contract.md); ADR [0001](../adr/0001-single-deployable-modular-monolith.md),
  [0007](../adr/0007-data-access-dapper-dbup-migration-job.md),
  [0008](../adr/0008-openapi-document-generation.md),
  [0009](../adr/0009-test-strategy.md)
- **Human decisions taken for this document (2026-11-29):**
  - **Five projects** (Api / Application / Domain / Persistence / Migrator). The AI recommended
    three (Domain / Api / Migrator) plus a guard script.
  - Persistence owns the **whole booking-transaction method**.
  - **Minimal APIs**.
- **Revised 2026-11-29 by human decision** (see [`ai-collaboration.md`](../ai-collaboration.md)
  Entry 15): Application references only Domain and base .NET. It reports booking outcomes through
  the `IBookingOutcomeSink` port, and an adapter in the Api writes the log event (§2, §3.2, §3.4,
  §4, §5).
- **Revised 2026-11-30 by human decision** (T5):
  - There is no `AddApplication`. `IServiceCollection` isn't part of base .NET (a scratch build of
    Application fails with CS0234 and CS0246), so the Api registers the Application services (§2,
    §3.4). The rejected option was a `Microsoft.Extensions.DependencyInjection.Abstractions`
    package in Application.
  - A client disconnect is recorded as outcome `Cancelled`, not `Error`. A booking transaction that
    throws still reports its lock wait, and an unknown wait is `null`, not zero. A failing outcome
    sink doesn't change the booking's result (§3.2, §4, §5).
  - Telemetry never changes a booking's outcome, in Persistence as well as in Application: a
    failing log call doesn't either (§4).
  - These changes are recorded here without an ADR (human approval, 2026-11-30, for
    implementation-level changes that contradict no accepted ADR and change no architectural
    semantics).
- **Revised 2026-11-30 by human decision** (T4): `AddPersistence` takes a `PersistenceOptions`,
  not an `IConfiguration`. Npgsql and Dapper don't bring the configuration or options types, and the
  alternatives were a new package or a Persistence reference to ASP.NET Core. `AddPersistence` checks
  the options and throws, so start-up still fails on a bad value. The Api binds the section (§3.3).
  The same decision lets `Persistence.Tests` reference the `Microsoft.AspNetCore.App` framework.

- **Revised 2026-11-30** (T6, implementation level: no accepted ADR is contradicted and no
  architectural semantics change):
  - `ParseResult.Invalid` carries the values that did parse, for the `ValidationFailed` facts (§3.4).
  - The timeouts are checked at composition, before `AddPersistence`, not with `ValidateOnStart`:
    `AddPersistence` checks its own settings while registering, so a later check would never be
    reached (§3.4).
  - The Api's two telemetry calls are guarded too, and the exception handler's log replaces the
    framework's (§4). A request that has timed out is answered `500` even if its booking then
    finishes (§4).
  - The console log is JSON with scopes (§5).
- **Revised 2026-11-30** (T7, implementation level: ADR 0008 is followed, and no architectural
  semantics change):
  - While the build writes the OpenAPI document, `Program` skips `AddDatabase` and turns off
    `ValidateOnBuild`, so the Application services can be registered without their ports. No
    stand-in ports are needed. Without this, a build run with `ASPNETCORE_ENVIRONMENT=Development`
    fails (§3.4).
  - The document has no `servers` entry. The framework would otherwise name the host of each
    request, and the served document would then differ from the committed one.
  - `KeyloopProblem.Status` uses strict number handling, and `FieldError.Field` defaults to `null`,
    so the schema says what the API writes: an integer `status`, and an optional `field` (§3.4).
- **Revised 2026-12-02** (T8 and T9, test support only, implementation level: no accepted ADR is
  contradicted and no architectural semantics change): `PostgresFixture` gains
  `AllowOwnerToSetAsync`, `ReadServerLogAsync` (T8), `RestartAsync` and `WithDurableSettings` (T9), and
  `VerificationArtifact` moves from Api.Tests into TestSupport so both test projects can write
  results (§3.6).

This document covers Phase 3 item 5: how the four HLD components (`architecture.md` §2.2) and the
migrator (ADR 0007) map to projects, namespaces and the interfaces between them. The Phase 4 tickets
in [`docs/plan/`](../plan/README.md) use the names below. When a ticket and this document disagree,
this document wins, and the ticket is fixed.

---

## 1. Projects

```
global.json                      SDK 10.0.201; test runner = Microsoft.Testing.Platform (ADR 0009)
Directory.Build.props            net10.0, Nullable, ImplicitUsings, TreatWarningsAsErrors,
                                 AnalysisLevel latest-recommended, EnforceCodeStyleInBuild
Directory.Packages.props         central package management, exact pins
Keyloop.Scheduler.slnx               solution
src/
  Keyloop.Scheduler.Domain/          Scheduling rules (pure). No package references
  Keyloop.Scheduler.Application/     Booking service, queries, ports (interfaces) incl. the outcome sink. Base .NET only
  Keyloop.Scheduler.Persistence/     Dapper + Npgsql: all SQL, the booking transaction, error mapping
  Keyloop.Scheduler.Api/             Composition root, Minimal API endpoints, parsing, Problem Details, outcome log adapter
  Keyloop.Scheduler.Migrator/        DbUp console app; embedded Scripts/000N_*.sql
tests/
  Keyloop.Scheduler.TestSupport/     PostgresFixture, FakeClock, CapturingLoggerProvider, SeedIds, TestData
  Keyloop.Scheduler.Domain.Tests/    Category=Unit
  Keyloop.Scheduler.Application.Tests/  Category=Unit (fake ports)
  Keyloop.Scheduler.Persistence.Tests/  Category=Integration (Testcontainers): schema, migrator, SQL, transaction
  Keyloop.Scheduler.Api.Tests/       Category=Integration / Concurrency (WebApplicationFactory + Testcontainers)
deploy/
  postgres/01-roles.sh           init script (data-model §7)
  api.Dockerfile, migrator.Dockerfile
docker-compose.yml, .env.example
scripts/verify.sh                the local gate (ADR 0009 rule 8)
docs/api/openapi.json            generated, committed (ADR 0008)
```

The solution file is `Keyloop.Scheduler.slnx`. `dotnet new sln` on SDK 10.0.201 creates the `.slnx`
format (recorded by T1, 2026-11-29).

## 2. Reference direction

```mermaid
flowchart LR
  api["Keyloop.Scheduler.Api<br/>(composition root)"] --> app["Keyloop.Scheduler.Application"]
  api --> per["Keyloop.Scheduler.Persistence"]
  per --> app
  per --> dom["Keyloop.Scheduler.Domain"]
  app --> dom
  mig["Keyloop.Scheduler.Migrator"]
```

| Project | May reference | Must not reference | Packages |
|---|---|---|---|
| Domain | nothing | everything else | none |
| Application | Domain | Persistence, Api, Npgsql, Dapper, ASP.NET Core, any logging package | none: Domain and base .NET (`Microsoft.NETCore.App`) only. Outcomes are reported through `IBookingOutcomeSink` (§5) |
| Persistence | Application (implements its ports), Domain | Api, ASP.NET Core | Npgsql 10.0.4, Dapper 2.1.100 |
| Api | Application, Persistence (only in `Program.cs` / DI registration), Domain (types only) | Dapper, Npgsql types outside DI registration | `Microsoft.AspNetCore.OpenApi` 10.0.15, `Microsoft.Extensions.ApiDescription.Server` 10.0.15 (T7) |
| Migrator | nothing | every other project | dbup-postgresql 7.0.1 |

An architecture test in `Domain.Tests` (T1) enforces the first two rows by reading
`Assembly.GetReferencedAssemblies()`, with no extra package.

**DI types.** Application has none, so the Api registers its services (§3.4). Persistence's
`AddPersistence` uses `IServiceCollection`, and its booking transaction uses `ILogger`. Npgsql
10.0.4 depends on `Microsoft.Extensions.Logging.Abstractions`, which depends on
`Microsoft.Extensions.DependencyInjection.Abstractions`, so
Persistence declares no package beyond its row and doesn't reference ASP.NET Core (checked on
builds of T4 commit `339b682` and of T4 as merged, `0107d37`, 2026-11-30). If an Npgsql upgrade
dropped them, Persistence would stop compiling. No architecture test covers the Persistence row.

**Why Persistence owns the whole booking transaction.** ADR 0005 requires the lock, the under-lock
key check, the overlap query, the pick and the insert to run in one transaction, in a fixed order.
ADR 0007 rule 5 requires the transaction to be "one method" in Persistence. So
`BookingTransaction.ExecuteAsync` runs statements 4–10 (data-model §5) and calls `Allocation.Pick`
(Domain) between statements 8 and 9. Application never sees a connection or a transaction.

## 3. Interfaces between projects

These are the exact names the tickets use. Every type is a C# `record` or `sealed record`, unless
it's marked as an interface or a static class.

### 3.1 Domain (`Keyloop.Scheduler.Domain`)

| Type | Signature | Notes |
|---|---|---|
| `ServiceInterval` | `readonly record struct ServiceInterval(DateTime StartUtc, DateTime EndUtc)`; `static ServiceInterval From(DateTimeOffset startAt, int durationMinutes)`; `bool Overlaps(ServiceInterval other)` | Half-open `[start, end)`. Both values are `DateTimeKind.Utc`. End = start + duration in UTC (I-5) |
| `OpeningHours` | `record OpeningHours(int IsoDayOfWeek, TimeOnly OpensAt, TimeOnly ClosesAt)` | One row from `dealership_opening_hours` |
| `OpeningHoursRule` | `static int LocalIsoDayOfWeek(DateTime startUtc, TimeZoneInfo zone)`; `static bool IsWithin(ServiceInterval interval, TimeZoneInfo zone, OpeningHours? dayWindow)` | data-model §9. `dayWindow == null` means closed. A window for any day but the local start day throws `ArgumentException` |
| `BookingRuleCode` | `enum { CustomerNotFound, VehicleNotFound, VehicleNotOwnedByCustomer, ServiceTypeNotFound, DealershipNotFound, StartInPast, StartTooFarAhead, OutsideOpeningHours }` | Declared in contract §5.2 catalogue order |
| `BookingRuleInputs` | `record BookingRuleInputs(bool CustomerExists, bool VehicleExists, bool VehicleOwnedByCustomer, int? DurationMinutes, TimeZoneInfo? DealershipZone, OpeningHours? DayWindow, DateTimeOffset StartAt)` | `null` duration means unknown service type; `null` zone means unknown dealership |
| `BookingRules` | `static IReadOnlyList<BookingRuleCode> Evaluate(BookingRuleInputs inputs, DateTimeOffset now)` | Stage 3 (contract §2.3): every rule that can be checked, in enum order. Empty means pass. The horizon is the constant `BookingHorizonMonths` (6), applied as `now.ToUniversalTime().AddMonths(6)` (requirements A-12) |
| `Resource` | `record Resource(Guid Id, string Code)` | A bay or a technician |
| `BusyAppointment` | `record BusyAppointment(Guid ServiceBayId, Guid TechnicianId, Guid VehicleId)` | One row of statement 8 |
| `AvailabilityReason` | `enum { NoBayAvailable, NoQualifiedTechnicianAvailable, VehicleAlreadyBooked }` | Catalogue order |
| `AllocationResult` | `abstract record AllocationResult`; `sealed record Allocated(Resource Bay, Resource Technician)`; `sealed record NotAvailable(IReadOnlyList<AvailabilityReason> Reasons)` | `Reasons` is non-empty and in enum order |
| `Allocation` | `static AllocationResult Pick(IReadOnlyList<Resource> bays, IReadOnlyList<Resource> qualifiedTechnicians, IReadOnlyList<BusyAppointment> overlapping, Guid vehicleId)` | Lowest `Code` by `string.CompareOrdinal`, then `Id` (data-model §10.4). Reports **every** failed reason (FR-4) |
| `ReasonCodes` | `static string ToCode(this BookingRuleCode code)`; `static string ToCode(this AvailabilityReason reason)` | Upper-snake contract codes (`START_IN_PAST`, `NO_BAY_AVAILABLE`, …), contract §5.2. Used by the outcome log and the Api, so the spelling lives in one place |
| `RequestFingerprint` | `static byte[] Compute(Guid customerId, Guid vehicleId, Guid serviceTypeId, Guid dealershipId, DateTimeOffset startAt)` | Contract §6, layout `keyloop-booking-v1`. Returns 32 bytes |

### 3.2 Application (`Keyloop.Scheduler.Application`)

| Type | Signature | Notes |
|---|---|---|
| `CreateAppointmentCommand` | `record CreateAppointmentCommand(string IdempotencyKey, Guid CustomerId, Guid VehicleId, Guid ServiceTypeId, Guid DealershipId, DateTimeOffset StartAt)` | The key is already normalised to a lowercase hyphenated UUID by the Api parser |
| `ServiceTypeRef`, `ResourceRef` | `record ServiceTypeRef(Guid Id, string Code, string Name)`; `record ResourceRef(Guid Id, string Code)` | |
| `AppointmentView` | `record AppointmentView(Guid Id, string Status, Guid CustomerId, Guid VehicleId, Guid DealershipId, ServiceTypeRef ServiceType, ResourceRef ServiceBay, ResourceRef Technician, DateTime StartAtUtc, DateTime EndAtUtc)` | Exactly the contract §3.2 fields |
| `StoredBooking` | `record StoredBooking(AppointmentView Appointment, byte[] Fingerprint)` | Result of a key lookup |
| `ServiceTypeFacts` | `record ServiceTypeFacts(Guid Id, string Code, string Name, int DurationMinutes)` | |
| `DealershipFacts` | `record DealershipFacts(Guid Id, string TimeZoneId)` | |
| `BookingReferenceData` | `record BookingReferenceData(bool CustomerExists, bool VehicleExists, bool VehicleOwnedByCustomer, ServiceTypeFacts? ServiceType, DealershipFacts? Dealership)` | Statement 2, without opening hours |
| `BookingResources` | `record BookingResources(IReadOnlyList<Resource> Bays, IReadOnlyList<Resource> QualifiedTechnicians)` | Statement 3 |
| `BookingTransactionRequest` | `record BookingTransactionRequest(CreateAppointmentCommand Command, ServiceTypeFacts ServiceType, ServiceInterval Interval, byte[] Fingerprint, BookingResources Resources, Guid NewAppointmentId)` | `NewAppointmentId` comes from `Guid.CreateVersion7()` in Application (data-model §1) |
| `BookingTransactionResult` | `abstract record BookingTransactionResult(TimeSpan LockWait)` with **nested** sealed subtypes `BookingTransactionResult.Confirmed(AppointmentView Appointment, TimeSpan LockWait)`, `.Replayed(AppointmentView Appointment, TimeSpan LockWait)`, `.KeyReused(TimeSpan LockWait)`, `.Unavailable(IReadOnlyList<AvailabilityReason> Reasons, TimeSpan LockWait)`, `.Busy(TimeSpan LockWait)` | Every non-exceptional outcome of statements 4–10 and ADR 0007 rule 4. Nested, so the names don't collide with `BookingOutcome`'s |
| `IAppointmentReader` (interface) | `Task<AppointmentView?> GetByIdAsync(Guid id, CancellationToken ct)`; `Task<StoredBooking?> FindByIdempotencyKeyAsync(string key, CancellationToken ct)` | Statements 1 and fetch-by-ID. Both may honour `ct` (contract §4) |
| `IReferenceDataReader` (interface) | `Task<BookingReferenceData> LoadAsync(CreateAppointmentCommand command, CancellationToken ct)`; `Task<OpeningHours?> GetOpeningHoursAsync(Guid dealershipId, int isoDayOfWeek, CancellationToken ct)`; `Task<BookingResources> LoadResourcesAsync(Guid dealershipId, Guid serviceTypeId, CancellationToken ct)`; `Task<IReadOnlyList<DealershipFacts>> ListDealershipTimeZonesAsync(CancellationToken ct)` | Statements 2–3, plus the startup time-zone check (data-model §9) |
| `IBookingTransaction` (interface) | `Task<BookingTransactionResult> ExecuteAsync(BookingTransactionRequest request)` | **No `CancellationToken` parameter, on purpose:** booking statements 4–10 must never be cancelled between `COMMIT` and the result (contract §4). Unexpected failures throw (see §4), carrying their lock wait (`FailedTransactionLockWait`) |
| `FailedTransactionLockWait` | `static class` with `static void Attach(Exception failure, TimeSpan lockWait)`; `static TimeSpan? Find(Exception failure)` | How a transaction that throws reports its lock wait. Uses `Exception.Data`, so the exception keeps its type. `IBookingTransaction` attaches the measured wait to what it throws once it has asked for the lock (the wait so far, if the lock statement itself failed), and zero if it fails before that. `null` from `Find` means unknown |
| `BookingOutcome` | `abstract record BookingOutcome` with **nested** sealed subtypes `BookingOutcome.Created(AppointmentView Appointment)`, `.KeyReused()`, `.Rejected(IReadOnlyList<BookingRuleCode> Rules)`, `.Unavailable(IReadOnlyList<AvailabilityReason> Reasons)`, `.Busy()` | What the Api maps to HTTP. A replay is `Created`, because the contract makes replay identical to the original |
| `BookingService` | `Task<BookingOutcome> CreateAsync(CreateAppointmentCommand command, CancellationToken ct, CancellationToken clientAborted)` | Booking order of `architecture.md` §3.1, items 2–7. Calls `IBookingOutcomeSink.Record` once per call (§5). `ct` is the request's token, which reads honour. `clientAborted` fires only when the client disconnects. It cancels nothing and only selects outcome `Cancelled` (§5) |
| `AppointmentQueries` | `Task<AppointmentView?> GetAsync(Guid id, CancellationToken ct)` | FR-5 |
| `BookingOutcomeKind` | `enum { Confirmed, Replayed, ValidationFailed, KeyReused, Rejected, Unavailable, Busy, Cancelled, Error }` | The §5 `Outcome` values |
| `BookingOutcomeFacts` | `sealed record BookingOutcomeFacts(BookingOutcomeKind Outcome, string? IdempotencyKey, Guid? DealershipId, Guid? ServiceTypeId, DateTime? StartAtUtc, DateTime? EndAtUtc, IReadOnlyList<string> Reasons, Guid? ServiceBayId, Guid? TechnicianId, TimeSpan? LockWait)` | Exactly the §5 facts, nothing else: no exception object, no names or personal data. `null` means unknown (a `400`, or an error before the fact was known). `Reasons` holds contract codes (`ReasonCodes.ToCode`), empty if none. `ServiceBayId`/`TechnicianId` are set only for `Confirmed`/`Replayed`. `LockWait` is zero if the lock was never requested, and `null` if the transaction threw without reporting a wait |
| `IBookingOutcomeSink` (interface) | `void Record(BookingOutcomeFacts facts)` | The outcome-reporting port, synchronous. Implemented and registered by the Api (`LoggingBookingOutcomeSink`, §3.4). If it throws, `BookingService` keeps the booking's result (§4) |

### 3.3 Persistence (`Keyloop.Scheduler.Persistence`)

| Type | Signature | Notes |
|---|---|---|
| `PersistenceOptions` | `ConnectionString` (string, required), `LockTimeoutMs` (int, required, > 0), `CommandTimeoutSeconds` (int, default 10), `MaxPoolSize` (int, default 80), `ConnectTimeoutSeconds` (int, default 5, > 0) | Config section `Persistence`, bound by the Api. Values are from data-model §10.2. Checked by `AddPersistence` |
| `PersistenceServiceCollectionExtensions` | `static IServiceCollection AddPersistence(this IServiceCollection services, PersistenceOptions options)` | Throws `InvalidOperationException`, without the connection string, if the options are not valid. Registers the options, one `NpgsqlDataSource` (pool and timeouts applied through `NpgsqlConnectionStringBuilder`) and the three port implementations. The host provides logging |
| `AppointmentReader`, `ReferenceDataReader` | implement `IAppointmentReader`, `IReferenceDataReader` | Statements 1–3, fetch by ID |
| `BookingTransaction` | implements `IBookingTransaction` | Statements 4–10 in **one method** (ADR 0007 rules 1–6). Whatever it throws carries `FailedTransactionLockWait` (§3.2) |
| `InsertErrorMapper` | `static InsertErrorKind Classify(PostgresException e, bool raisedByInsert)`; `static BookingTransactionResult? MapAfterRelookup(InsertErrorKind kind, StoredBooking? stored, byte[] requestFingerprint, TimeSpan lockWait)` | ADR 0007 rule 4 / data-model §6, in one place. Pure, so every row is unit-testable. `null` means "unexpected" (`23505` with the key not stored): the caller logs an error and throws `UnexpectedInsertConflictException` |
| `InsertErrorKind` | `enum { IdempotencyKeyUnique, VehicleOverlap, InsertDeadlock, BayOrTechnicianOverlap, LockTimeout, OtherConstraint, Unexpected }` | `InsertDeadlock` is a `40P01` raised by statement 9 only (`raisedByInsert`), followed by the same key lookup as `VehicleOverlap` (ADR 0011) |
| `LockProtocolViolationException`, `LockRowMissingException`, `UnexpectedInsertConflictException` | `sealed class … : Exception` | Thrown after rollback and logging. The Api maps them to `500` |
| `Sql` | `internal static class` holding the SQL text constants, plus `static string SetLockTimeout(int milliseconds)` (formats with `CultureInfo.InvariantCulture`) | All SQL in one file, including the one literal (ADR 0007 rule 5) |

### 3.4 Api (`Keyloop.Scheduler.Api`)

| Type | Signature | Notes |
|---|---|---|
| `Program` | top-level statements, plus `public partial class Program;` | The composition root. Registers `BookingService` and `AppointmentQueries` as singletons: both are stateless. T5 registers them as factories, so the app starts before their ports are registered; T6 makes them plain registrations, which ASP.NET Core checks at start-up in Development. Exposed for WebApplicationFactory (ADR 0009) |
| `HttpOptions` | `RequestTimeoutSeconds` (int, default 15) | Config section `Http`, bound while composing |
| `TimeZoneStartupCheck` | `sealed class TimeZoneStartupCheck : IHostedService`; `StartAsync` calls `StartupValidation.ValidateTimeZonesAsync` | A failure stops host start-up |
| `StartupValidation` | `static void ValidateTimeouts(PersistenceOptions p, HttpOptions h)` (throws `OptionsValidationException`); `static Task ValidateTimeZonesAsync(IReferenceDataReader reader, CancellationToken ct)` | Lock < command < HTTP (ADR 0007 rule 2a); every zone resolves (data-model §9). `ValidateTimeouts` runs while composing, before `AddPersistence`. Skipped when the entry assembly is `GetDocument.Insider` (ADR 0008 rule 3) |
| `DatabaseRegistration` | `static void AddDatabase(this WebApplicationBuilder builder, HttpOptions http)` | Binds `Persistence`, validates the timeouts, calls `AddPersistence` and adds `TimeZoneStartupCheck`: the one call T7 skips |
| `RequestTimeouts`, `ClientAbortedFeature` | `AddKeyloopRequestTimeouts(HttpOptions)`, `UseClientAbortedToken()`, `HttpContext.ClientAborted()` | The default timeout policy (`500`), and the request's token saved before `UseRequestTimeouts` replaces it |
| `CreateAppointmentRequest` | `record CreateAppointmentRequest(Guid CustomerId, Guid VehicleId, Guid ServiceTypeId, Guid DealershipId, DateTimeOffset StartAt)` | Filled by the parser, after validation. Declared as the accepted body for OpenAPI (contract §8) |
| `AppointmentResponse` | record matching contract §3.2, with `string` times formatted `yyyy-MM-ddTHH:mm:ssZ` | Built from `AppointmentView` |
| `FieldError` | `record FieldError(string Code, string? Field = null)` | One `errors[]` entry. The default makes `field` optional in the OpenAPI schema, as it is on the wire (T7) |
| `CreateAppointmentParser` | `static ParseResult Parse(ReadOnlySpan<byte> body, string? idempotencyKeyHeader)`; `ParseResult` = `Ok(CreateAppointmentCommand)` or `Invalid(IReadOnlyList<FieldError> Errors, string? IdempotencyKey, Guid? DealershipId, Guid? ServiceTypeId, DateTimeOffset? StartAt)` | Contract §2.1–2.2, with errors sorted as §5.1 requires. Uses `Utf8JsonReader`, never model binding. `startAt` must match the RFC 3339 shape before .NET parses it: `TryParseExact` alone also takes `+0100` and `+1:00` |
| `UuidText` | `static bool TryParse(string? text, out Guid value)` | The one spelling accepted, 8-4-4-4-12 in either case (contract §1): body IDs, the key and the path ID |
| `IdempotencyKeyParser` | `static bool TryParse(string? header, out string normalisedKey)` | Quoted Structured Field string or bare UUID, any case, normalised to lowercase |
| `ProblemCatalogue` | `static ProblemSpec For(string code)`; `ProblemSpec(int Status, string Type, string Title)` | Contract §5.2, verbatim |
| `KeyloopProblem` | `record KeyloopProblem(string Type, string Title, int Status, string Detail, string Code, IReadOnlyList<FieldError> Errors, string TraceId)` | The **one** problem schema (contract §5.1, ADR 0008 rule 4) |
| `ProblemWriter` | `static IResult Problem(HttpContext ctx, string code, IReadOnlyList<FieldError> errors, string detail)`; `static IResult FrameworkProblem(HttpContext ctx, int status)` | The only way an error body is written. Sets `traceId` from `Activity.Current`. Neither depends on the `Accept` header |
| `ProblemPipeline`, `UnhandledExceptionHandler` | `AddKeyloopProblems()`, `UseKeyloopProblems()` | The exception handler and status-code pages. A `BadHttpRequestException` keeps its status (the `413`); a routing `415` gets the contract's shape |
| `AppointmentEndpoints` | `static IEndpointRouteBuilder MapAppointments(this IEndpointRouteBuilder app)` | `POST /appointments`, `GET /appointments/{id}` |
| `BookingResults` | `static IResult From(HttpContext ctx, BookingOutcome outcome)` | Contract §4 and the §5.1 entry fields, in one place |
| `BestEffort` | `static void Run(string what, Action telemetry)` | The Api's telemetry guard, with the standard-error fallback (§4) |
| `LoggingBookingOutcomeSink` | `sealed class LoggingBookingOutcomeSink(ILogger<LoggingBookingOutcomeSink> logger) : IBookingOutcomeSink` | The only writer of the §5 event. Maps the facts to the §5 properties and chooses the level. Registered in `Program.cs` (composition root) |
| `BookingLog` | `static partial class` with `[LoggerMessage(EventId = 1000, EventName = "BookingOutcome")]` methods | Owned by the Api, used only by `LoggingBookingOutcomeSink` (§5) |

### 3.5 Migrator (`Keyloop.Scheduler.Migrator`)

| Type | Signature | Notes |
|---|---|---|
| `MigrationRunner` | `public static int Run(string ownerConnectionString, TextWriter log)` | Exit code 0 means success. Embedded scripts, one transaction per script (ADR 0007 Part 2). Also called by `PostgresFixture` |
| `Program` | reads `SCHEDULER_OWNER_CONNECTION` from the environment, returns `MigrationRunner.Run(...)` | |

### 3.6 TestSupport (`Keyloop.Scheduler.TestSupport`)

| Type | Signature | Notes |
|---|---|---|
| `PostgresFixture` | xUnit assembly fixture (`IAsyncLifetime`): `string OwnerConnectionString`, `string AppConnectionString`, `Task ResetAsync()`, `Task<IsolatedDatabase> CreateIsolatedDatabaseAsync()`; `record IsolatedDatabase(string Name, string OwnerConnectionString, string AppConnectionString) : IAsyncDisposable` (drops the database on dispose); `Task AllowOwnerToSetAsync(string parameter)`; `Task<string> ReadServerLogAsync()`; `Task RestartAsync()` (stops and starts the same container, then recomputes the connection strings); `static PostgresFixture WithDurableSettings()` (`fsync`, `full_page_writes`, `synchronous_commit` back on) | ADR 0009 rule 3. `RestartAsync` and `WithDurableSettings` are for a fixture of the test's own (T9-01) |
| `FakeClock` | `sealed class FakeClock : TimeProvider`; `FakeClock(DateTimeOffset now)`; `void Set(DateTimeOffset now)`; `override DateTimeOffset GetUtcNow()`; `int UtcNowCalls` (count of `GetUtcNow` calls) | The call count lets T5 prove that a replay never reads the clock |
| `CapturingLoggerProvider` | `IReadOnlyList<CapturedLog> Entries`; `CapturedLog(LogLevel Level, EventId EventId, string Message, IReadOnlyDictionary<string, object?> State, string? TraceId, string Category, Exception? Exception)` | NFR-7 assertions |
| `SeedIds` | `static class` with the seed UUIDs (T2) | |
| `PgActivity` | `static Task WaitForBlockedAppSessionAsync(string appConnectionString, TimeSpan timeout)`; `static Task<int> CountIdleInTransactionAsync(string appConnectionString)` | Polls `pg_stat_activity` (`usename = 'scheduler_app'`, `wait_event_type = 'Lock'`), so two-session tests coordinate on real blocking, not sleeps. It connects as `scheduler_app`: PostgreSQL hides another role's `state` and `wait_event_type`, from the owner too (observed in T4) |
| `TestData` | `static Task<(Guid CustomerId, Guid VehicleId)> AddCustomerWithVehicleAsync(string ownerConnectionString)`; `static Task InsertAppointmentAsync(string ownerConnectionString, …)` | Arranges data as the owner. The seed is not changed |
| `VerificationArtifact` | `static Task WriteAsync(string testId, object measurements)` | Writes `artifacts/verification/<testId>.json` (git-ignored) for `test-results.md` (T8, T9) |

Helpers that stay inside one test project are not listed here: `KeyloopApiFactory` and
`ProblemAssert` (Api.Tests), `ParallelSender` (Api.Tests, T8) and the port fakes, including a
recording `IBookingOutcomeSink` (Application.Tests).

## 4. Error flow across layers

- **Expected outcomes** are values: `BookingTransactionResult` becomes `BookingOutcome`, which
  becomes an HTTP status.
- **Unexpected failures throw:** `LockProtocolViolationException`, `LockRowMissingException`,
  `UnexpectedInsertConflictException`, `NpgsqlException`, and anything else.
  - Persistence rolls back explicitly. For the failures it diagnoses (lock row missing, lock-protocol
    violation, unexpected insert conflict), it logs one Error entry with the specifics (for example
    the dealership ID) before it throws (ADR 0007 rule 2b). Tests that need "the error log naming X"
    assert on this entry, whose category is `Keyloop.Scheduler.Persistence.*`.
  - **If the rollback fails** (ADR 0007 rule 2b, unchanged; this design revised 2026-11-30 by
    human decision), that failure gets its own Error entry, which names the original error. The
    original error still
    decides the outcome. For a unique-key or vehicle conflict, the conflict also gets its own
    Warning entry, and the key is looked up once on a new connection.
  - **If the lookup after a conflict fails**, on either connection, Persistence logs an Error entry,
    gives no outcome and throws the original conflict. Nothing is retried.
  - Application records outcome `Error` through `IBookingOutcomeSink` (NFR-7, §5) and rethrows.
    The Api adapter writes that event at Error level. The exception object is not part of it.
  - The Api exception handler logs the exception once, with the trace ID, and writes
    `500 INTERNAL_ERROR` through `ProblemWriter`. Its log is guarded like every other telemetry
    call. It also suppresses the middleware's own log (`SuppressDiagnosticsCallback`), which is
    unguarded and runs before the handler: with it, a logger that throws loses the problem response
    (T6, observed by removing each guard).
  - Nothing else catches exceptions (AGENTS.md §6: no silent swallowing), apart from the cases
    below.
- **Client disconnect:** if `clientAborted` is cancelled and an `OperationCanceledException` ends the
  call before the transaction starts, Application records `Cancelled` instead of `Error` and
  rethrows. The Api's request timeout cancels the request's token but not `clientAborted`, so it
  stays `Error`. The tokens are read when the failure surfaces, not when it started: if the client
  also disconnects while a timed-out read is still unwinding, it's recorded as `Cancelled`.
- **A booking that finishes after its request timed out:** the transaction takes no token. The Api
  doesn't send the late result; it lets the timeout answer `500 INTERNAL_ERROR` (contract §4). The
  outcome event still says what happened, and a retry with the same key returns what was stored. A
  late result would be written with a cancelled token, and a body written that way can arrive cut
  short (T6 probe, with a large body).
- **Telemetry never changes a booking's outcome** (human decision 2026-11-30), in Application,
  in Persistence and in the Api. The bullets below say how.
- **A failing Persistence log call:** every one goes through `BookingTransactionLog`, which catches
  what the logger throws and writes the log method, the dealership ID and the failure to standard
  error. The result, or the exception being thrown, is unchanged, so a lock timeout stays `Busy`
  and a failed rollback's log never replaces the original error (ADR 0007 rules 2b and 4). The log
  entry may be lost; a logging provider that still works may have received it. Standard error
  doesn't repeat the entry's details, such as the SQLSTATE or the constraint.
- **A failing outcome sink:** `BookingService` catches what `Record` throws and writes it to standard
  error, which doesn't depend on the logging pipeline. The booking's result, or its own exception,
  is unchanged. The outcome event may be lost. The Api guards its own `ValidationFailed` call the
  same way, and its exception log (`BestEffort`, T6).
- **If the standard-error fallback fails too** (formatting the exception, or writing it), in any
  of these layers, it's ignored without a report. These catches, one per layer, are the only
  exceptions to the AGENTS.md §6 rule against silent swallowing, because throwing would change the
  outcome.
- **Lock wait of a failed transaction:** Application catches the transaction's exception only to read
  `FailedTransactionLockWait`, then rethrows it unchanged.

## 5. Booking outcome log event (NFR-7, `architecture.md` §7)

One event per booking request, `EventId 1000`, `Information` level (`Error` for outcome `Error`).
The one exception: if the sink itself fails, the event may be lost and standard error says so (§4).
Named properties:
- `Outcome`: one of `Confirmed`, `Replayed`, `ValidationFailed`, `KeyReused`, `Rejected`,
  `Unavailable`, `Busy`, `Cancelled`, `Error`;
- `IdempotencyKey`, `DealershipId`, `ServiceTypeId`, `StartAtUtc`, `EndAtUtc` (the two times are
  text in the contract §1 format, `2026-06-01T08:00:00Z`: a log formatter would otherwise write
  them without a zone);
- `Reasons`: codes joined with commas, empty if none;
- `ServiceBayId`, `TechnicianId`: when confirmed or replayed;
- `LockWaitMs`: 0 if the lock was never requested; `null`, never 0, if the wait is unknown.

The trace ID comes from the logging scope (`Activity.Current`), not a property. IDs only, no names.
The console log is JSON with scopes (`AddJsonConsole`, built into .NET): the default console prints
neither the scope, which holds the trace ID (contract §7), nor the named properties.

**Who writes it.** Application decides the outcome and supplies the facts; the Api emits the event.
- `BookingService` calls `IBookingOutcomeSink.Record` once per booking request, with a
  `BookingOutcomeFacts` (§3.2) built at the point where it knows the facts. That includes outcomes
  `Cancelled` and `Error`, whose exception it then lets through (§4).
- The Api records `ValidationFailed` through the same sink, because stage 1 runs there, so there is
  one event path. For a `400` the fields that failed to parse are left empty (`null` in the facts).
- `LoggingBookingOutcomeSink` (Api, §3.4) uses the existing logging pipeline. It owns `BookingLog`
  (the `[LoggerMessage]` method), the level, and the mapping to the properties above: `Reasons` joined
  with commas, `LockWait` in milliseconds as `LockWaitMs`.

Application references no logging package (§2).

## 6. Conventions

- Namespaces follow folders. Types are `internal` unless another project needs them.
  `InternalsVisibleTo` is allowed for the matching test project only.
- Time comes only from `TimeProvider` (registered as `TimeProvider.System` and replaced in tests).
  `DateTime.Now` and `DateTime.UtcNow` are not used outside `TimeProvider`.
- Persistence takes no request `CancellationToken` for statements 4–10 (contract §4). Reads may.
- No product code reads environment variables directly, except `Migrator/Program.cs`. Everything
  else goes through `IConfiguration` and options.

---

### Assumptions
- `Microsoft.Extensions.Logging.Abstractions` (for `ILogger` and `[LoggerMessage]`) can be
  referenced by Application from the .NET 10 shared framework, with no new package — status:
  rejected (T1, 2026-11-29: a scratch build of Application using it fails with CS0234/CS0246; the
  assembly ships in `Microsoft.AspNetCore.App`, not `Microsoft.NETCore.App`). Replaced by the
  `IBookingOutcomeSink` port and the Api adapter (§5)
- `Utf8JsonReader` lets the parser collect every field error in one pass, including duplicate and
  unknown properties — status: confirmed (T6, `CreateAppointmentParserTests`)

### Risks
- **Pass-through layers:** with Persistence owning the transaction, Application is thin. Low
  impact; this is the trade-off accepted with the five-project layout. Mitigation: Application keeps
  real logic (booking order, stage-3 evaluation, deciding and reporting each outcome through
  `IBookingOutcomeSink`) with its own tests (T5).
- **Interface drift between tickets:** medium likelihood, medium impact. Mitigation: §3 is the
  single list of names. Tickets link here, and the builder check compares them.

### Verification
- Traced every HLD component (`architecture.md` §2.2) to a project, and every data-model §5
  statement to a method: statements 1 and fetch → `AppointmentReader`; 2–3 → `ReferenceDataReader`;
  4–10 → `BookingTransaction.ExecuteAsync`.
- Traced every contract §4 outcome to a `BookingOutcome` or exception path (§4 above), and every
  ADR 0007 rule 4 row to `InsertErrorMapper`.
- Revision 2026-11-29: listed the local SDK's shared frameworks (`ls <dotnet>/shared/*/10.0.*/`).
  `Microsoft.Extensions.Logging.Abstractions.dll` is in `Microsoft.AspNetCore.App` and absent from
  `Microsoft.NETCore.App`, which agrees with T1's finding.
- Not verified: no code yet. Compile-level checks happen in T1 (references) and T3–T6 (signatures).
