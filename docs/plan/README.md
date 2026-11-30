# Phase 4 Implementation Plan — Tickets

- **Status:** Approved (2026-11-29). This is the Phase 4 work list; T0 is done and T1 is next.
- **Inputs:** [`requirements.md`](../design/requirements.md),
  [`architecture.md`](../design/architecture.md), [`data-model.md`](../design/data-model.md),
  [`api-contract.md`](../design/api-contract.md), [`code-layout.md`](../design/code-layout.md),
  ADRs [0001](../adr/0001-single-deployable-modular-monolith.md)–[0009](../adr/0009-test-strategy.md).
- **Decisions behind this plan:** [`ai-collaboration.md`](../ai-collaboration.md) Entry 10.
  - Five projects, Minimal APIs, Testcontainers, xUnit v3 with WebApplicationFactory.
  - Tickets sliced **layer by layer**, as the human chose. The AI recommended a walking skeleton
    with vertical slices.
  - The human's "T8 Verification + hand-off" is split into T8 and T9 so each stays reviewable.

> **For agentic workers:** implement one ticket at a time, in order, with
> `superpowers:test-driven-development`. Each ticket's "Steps" use checkbox syntax for tracking.
> A ticket is done only when its Definition of done holds. That includes `project-code-review` in a
> fresh subagent (CLAUDE.md, AGENTS.md §7.4).

---

## 1. Tickets

| # | Ticket | Projects touched | Depends on | Demonstrable result |
|---|---|---|---|---|
| [T0](T0-phase-3-close-out.md) | Phase 3 close-out (docs, human gate) | docs only | — | ADR 0009, `code-layout.md`, `api-contract.md` approved; Phase 4 opened |
| [T1](T1-solution-scaffold.md) | Solution scaffold and local gate | all (empty) | T0 | `scripts/verify.sh` green; architecture test enforces references |
| [T2](T2-database-migrator-compose.md) | Database, migrator, Compose, test fixture | Migrator, TestSupport, Persistence.Tests | T1 | `docker compose up` migrates a clean volume; schema, privilege and backstop tests green |
| [T3](T3-domain-rules.md) | Domain: pure scheduling rules | Domain, Domain.Tests | T1 | Interval, opening hours and DST, stage-3 rules, pick, fingerprint unit-tested |
| [T4](T4-persistence.md) | Persistence: SQL and the booking transaction | Application (ports), Persistence, Persistence.Tests | T2, T3 | Lock protocol, rule-4 mapping and timeouts proven against real PostgreSQL |
| [T5](T5-application.md) | Application: booking orchestration and outcome reporting | Application, Application.Tests | T3, T4 | Booking order, replay-before-time-rules, one outcome record per request proven with fake ports and a fake sink |
| [T6](T6-api.md) | Api: endpoints, parser, Problem Details, startup checks | Api, Api.Tests | T5 | AC-1 to AC-6 and AC-8 to AC-13 pass over HTTP; every contract §4 row tested |
| [T7](T7-openapi.md) | OpenAPI document (ADR 0008) | Api, Api.Tests, `docs/api/` | T6 | Generated and committed `openapi.json` agrees with the contract |
| [T8](T8-system-verification.md) | System verification: concurrency over HTTP | Api.Tests, `docs/verification/` | T6 | AC-7, the ADR 0007 contention suite, pool exhaustion, NFR-4 timings recorded |
| [T9](T9-hand-off.md) | Hand-off (Phase 5) | Api.Tests, README, docs | T7, T8 | Durability, plans at volume, clean-clone run, README, final report |

```mermaid
flowchart LR
  T0 --> T1
  T1 --> T2
  T1 --> T3
  T2 --> T4
  T3 --> T4
  T4 --> T5
  T5 --> T6
  T6 --> T7
  T6 --> T8
  T7 --> T9
  T8 --> T9
```

T2 and T3 are independent and can run in parallel. T7 and T8 are independent too.

**Required gate between T5 and T6** (human decision, 2026-11-30): T5 was built in parallel with T4,
so after the two are merged, the
[T4/T5 integration gate](T5-application.md#integration-gate-required-after-merging-t4) must pass.

## 2. Global constraints (apply to every ticket)

Values are copied from the accepted documents. A ticket that needs to break one stops, and the
change goes through an ADR (AGENTS.md §4).
- .NET SDK **10.0.201**, target **net10.0** (ADR 0002). No package targeting .NET 11 and no
  `Microsoft.*` **11.x** package, directly or transitively (ADR 0007 rule 7, ADR 0008 rule 1,
  ADR 0009).
- Exact pins in `Directory.Packages.props`:

  | Package | Version | Used by |
  |---|---|---|
  | Npgsql | 10.0.4 | Persistence, Migrator (through DbUp) |
  | Dapper | 2.1.100 | Persistence |
  | dbup-postgresql | 7.0.1 | Migrator |
  | Microsoft.AspNetCore.OpenApi | 10.0.15 | Api (T7) |
  | Microsoft.Extensions.ApiDescription.Server | 10.0.15 | Api (T7) |
  | xunit.v3 | 4.0.3 | tests |
  | Microsoft.AspNetCore.Mvc.Testing | 10.0.15 | Api.Tests |
  | Testcontainers.PostgreSql | 4.17.0 | TestSupport |

  No other package without approval (AGENTS.md §3). The last three depend on ADR 0009 being
  accepted.
- PostgreSQL image `postgres:18`. Schema `scheduler`. Roles `scheduler_owner` (migrator) and
  `scheduler_app` (API) (data-model §7).
- Timeouts: `lock_timeout` **3000 ms** < Npgsql Command Timeout **10 s** < HTTP request timeout
  **15 s**. Pool **80**, connect timeout **5 s** (data-model §10.2). Tests may lower them; the order
  must still hold.
- All SQL in Persistence and parameterised. The only literal is the validated `lock_timeout`
  integer (ADR 0007 rule 5).
- No secrets in the repo: `.env` is git-ignored, and `.env.example` holds placeholders (AGENTS.md §9).
- No personal data in code, seed, fixtures or logs. IDs and short codes only (data-model §1).
- Build: `TreatWarningsAsErrors`, `dotnet format --verify-no-changes` clean (AGENTS.md §6).
- Time only through `TimeProvider` (NFR-8). Request times need an explicit offset. Stored times are
  UTC (A-9).

### Shared test conventions

- **Seed IDs** are defined once in [T2](T2-database-migrator-compose.md#seed-ids) and exposed as
  `SeedIds` in TestSupport.
- **Test clock baseline:** `FakeClock` starts at **2027-01-11T06:00:00Z** (a Monday, in GMT, so
  local time in `Europe/London` equals UTC). Acceptance-example times like "09:00" mean
  `2027-01-11T09:00:00Z`, unless a test says otherwise.
- **Trait per test:** `Category=Unit | Integration | Concurrency | Volume` (ADR 0009 rule 9).
- **Test names:** `Method_or_Feature__Condition__ExpectedResult`, e.g.
  `Book__OilChangeAt0900NothingBooked__Confirmed_B1_T1`. Test-case IDs in tickets (`T6-07`) go in
  the test's `DisplayName` or a comment, so results can be traced back.

## 3. Review focus

These are inputs the design implies but no acceptance example names. Each one has a test in the
ticket that owns the code.

| # | Input or condition | Expected behaviour | Pinned by |
|---|---|---|---|
| RF-1 | A booking that ends exactly at closing time, and one a minute over | Exactly at closing is accepted; one minute over is `OUTSIDE_OPENING_HOURS` | T3-05/06, T6-21 |
| RF-2 | A request time with a non-UTC offset (`+01:00`), and the same instant as `Z` | Same interval, same fingerprint, so a replay is not key reuse | T3-14, T6-30 |
| RF-3 | Duplicate JSON property (`"vehicleId"` twice) | `400` (the parser must not silently take the last value) | T6-15 |
| RF-4 | A booking at D1 while D2 is under a burst or held lock | Not delayed: lock wait ≈ 0 | T8-03 |
| RF-5 | Client disconnects mid-booking | The booking still commits or rolls back by itself. A retry with the same key returns the stored result | T5-09, T8-12 |

## 4. Traceability: every test the design names → exactly one owning ticket

Some tests are also exercised at another level ("also"). The owning ticket is the one whose
Definition of done depends on it. V-43 is the one exception: it is split into two halves with one
owner each, because Application supplies the outcome facts and the Api emits the event
(code-layout §5, revised 2026-11-29).

| ID | Test or check (source) | Owner | Also |
|---|---|---|---|
| V-01 | API tests for AC-1 to AC-6 and AC-8 to AC-12: status, codes, Problem Details (ADR 0003). AC-7 is V-06 | T6 | T3 rule level |
| V-02 | AC-8: same key and payload → original; same key, different payload → key reuse (ADR 0003) | T6 | T5 |
| V-03 | Retry after the start time (book 13:59 for 14:00, retry at 14:01 → original) (ADR 0003) | T6 | T5 |
| V-04 | Same key in parallel for two dealerships → one `201`, one key reuse (ADR 0003) | T8 | T4 deterministic |
| V-05 | No stack traces or internal IDs in error bodies (ADR 0003, NFR-6) | T6 | T9 sweep |
| V-06 | AC-7: 50 parallel → 1 confirmed, 49 availability rejections, no overlap; latency and lock wait recorded (ADR 0005) | T8 | — |
| V-07 | Parallel requests at different dealerships don't wait (ADR 0005) | T8 | — |
| V-08 | Same vehicle at two dealerships in parallel → one `201`, one `VEHICLE_ALREADY_BOOKED` (ADR 0005) | T8 | T4, T6 deterministic |
| V-09 | Backstop: a direct overlapping insert bypassing the lock → `23P01` (ADR 0005) | T2 | — |
| V-10 | Two-transaction lock-protocol test; Repeatable Read run documents the `23P01` (ADR 0005) | T4 | — |
| V-11 | Clean clone: `docker compose up` answers a booking (ADR 0006) | T9 | T2 |
| V-12 | No literal passwords in committed Compose or config (ADR 0006) | T2 | T9 |
| V-13 | Lock timeout applies inside the transaction and is reset afterwards on the pooled connection (ADR 0007) | T4 | — |
| V-14 | API refuses to start if the lock timeout is missing, zero, or not less than the Command and HTTP timeouts (ADR 0007) | T6 | — |
| V-15 | Contention suite parts 1–5 (ADR 0007) | T8 | — |
| V-16 | Isolation explicit even when the role's default is repeatable read (ADR 0007) | T4 | — |
| V-17 | Error mapping: `23P01` vehicle, `23505` key reuse, `55P03` (ADR 0007) | T4 | T6 over HTTP |
| V-18 | Double violation, both constraint orders, plus the control case (ADR 0007) | T4 | — |
| V-19 | Migrations from a clean volume; migrator exits 0, API starts after; re-run applies nothing (ADR 0007) | T2 | — |
| V-20 | Least privilege: DDL as the API role fails, plus the data-model §11 permission checks (ADR 0007, data-model §12) | T2 | — |
| V-21 | Review checks: no SQL concatenation; `SET LOCAL` first; `await using`; explicit `RollbackAsync` (ADR 0007) | T4 | — |
| V-22 | Contract agreement test (ADR 0008) | T7 | — |
| V-23 | Committed `openapi.json` is current after `dotnet build` (ADR 0008) | T7 | — |
| V-24 | Build without a database (ADR 0008) | T7 | — |
| V-25 | Served document equals committed document (ADR 0008) | T7 | — |
| V-26 | Pins: OpenAPI packages 10.0.15, `Microsoft.OpenApi` 2.x, no 11.x (ADR 0008) | T7 | T1 general pin check |
| V-27 | Seed integrity: one lock row per dealership; every time zone resolves (data-model §12) | T2 | T6 startup check |
| V-28 | Missing lock row fails fast: 500, rollback, zero inserts, logged (data-model §12) | T6 | T4 persistence level |
| V-29 | Constraint mapping, one test per data-model §6 row (data-model §12) | T4 | — |
| V-30 | Pick rule with the seed: AC-1 → B1+T1, AC-3 → B2+T2 (data-model §12) | T6 | T3 |
| V-31 | Opening hours and DST boundaries (data-model §12) | T3 | T6 |
| V-32 | Pool exhaustion across two dealerships (data-model §12, DM-1) | T8 | — |
| V-33 | Plans at volume: `EXPLAIN` statement 8 and the replay lookup (data-model §12) | T9 | — |
| V-34 | Storage per row with six indexes vs C-11 (data-model assumption) | T9 | — |
| V-35 | Status and body per contract §4 row (contract §10) | T6 | — |
| V-36 | Validation cases of contract §2.2, including no offset, `09:00:30Z`, `09:00:00.5Z`, key forms (contract §10) | T6 | — |
| V-37 | Combined stage-3 failures; stage 3 never reports availability (contract §10) | T6 | T3, T5 |
| V-38 | Fingerprint vectors as unit tests (contract §10) | T3 | — |
| V-51 | A replay with the `+01:00` / `Z` variant returns the original `201` (contract §10) | T6 | — |
| V-39 | Start equal to now is accepted (contract §10) | T6 | T3 |
| V-40 | No-leak check on every error response; `traceId` present (contract §10) | T6 | — |
| V-41 | NFR-2: restart after confirm, record still readable | T9 | — |
| V-42 | NFR-4: booking p95 < 500 ms, read p95 < 300 ms, measured | T8 | — |
| V-43 | NFR-7: one structured outcome event per booking with the §7 fields, no personal data. T5 owns the facts, recorded once per request through `IBookingOutcomeSink`; T6 owns emitting the log event (fields, level, trace ID) | T5, T6 | T8 (lock wait) |
| V-44 | Contract assumption: `DateTimeOffset` without an offset is never read as local time | T6 | — |
| V-45 | Contract assumption: `traceId` format matches the framework default | T6 | — |
| V-46 | Contract assumption: `Retry-After: 1` is sensible (burst clears in about 1 s) | T8 | — |
| V-47 | ADR 0007 assumptions: exclusion checks wait (T4-14); `lock_timeout` bounds implicit waits (T4-23); `BeginTransactionAsync(ReadCommitted)` really is Read Committed (T4-11) | T4 | — |
| V-48 | data-model assumption: Npgsql `Timeout` bounds the wait for a pooled connection (T8-15) | T8 | — |
| V-49 | data-model assumption: the API image has IANA time-zone data (API starts under Compose with the zone check, T9-05) | T9 | T2 (file present) |
| V-50 | ADR 0007 assumption: Compose supports `service_completed_successfully` | T2 | — |

### Requirements coverage

| Requirement | Tickets with test cases |
|---|---|
| FR-1 request and validation | T3, T5, T6 |
| FR-2 availability over the whole interval | T3, T4, T6 |
| FR-3 confirm and persist atomically | T4, T6, T8 |
| FR-4 reject with every reason | T3, T4, T6 |
| FR-5 fetch | T4, T6 |
| NFR-1 no double booking | T2 (backstop), T4, T8 |
| NFR-2 durability | T9 |
| NFR-3 idempotency | T3 (fingerprint), T4, T5, T6, T8 |
| NFR-4 latency | T8 |
| NFR-5 stateless, single instance | design review (no test); T9 report |
| NFR-6 security (validation, no leaks, no secrets) | T2, T6, T9 |
| NFR-7 observability | T5, T6, T8 |
| NFR-8 one command, tests, injectable clock | T1, T2, T9 |
| AC-1 to AC-6, AC-8 to AC-13 | T6 (HTTP); rule-level parts in T3 |
| AC-7 | T8 |
| I-1, I-2, I-7 overlaps | T2 (constraints), T4 (protocol), T8 (burst) |
| I-3, I-4, I-6 qualification, ownership | T2 (FKs), T3, T6 |
| I-5 end = start + duration | T3 |

---

### Assumptions
- ADR 0009 and `code-layout.md` are accepted as drafted. If not, T1–T9 are revised before T1
  starts — status: open (T0)
- The seed has no Sunday opening (data-model §8, Monday to Saturday), so DST-day bookings with the
  seed are closed-day rejections. The transition itself is unit-tested with a seven-day window
  (T3) — status: open (AI call, marked in T3)

### Risks
- **Layer-by-layer means no HTTP-level acceptance evidence until T6:** medium likelihood that an
  integration mismatch shows up late. Mitigation: T4's real-PostgreSQL tests and T5's
  port-contract tests, with the code-layout §3 names fixed up front.
- **T6 is the largest ticket:** reviewers may find it heavy. Mitigation: its steps are grouped
  (parser, problems, endpoints, acceptance) and can be committed and reviewed in that order.

### Verification
- See §4: each of V-01 to V-51 has exactly one owner (V-43: one per half, see §4). A
  builder-check subagent cross-checked the list against the design docs and found gaps, now fixed (V-01/V-38 split, V-47 and V-48 given
  real tests, V-49 owner moved, V-29 integration rows added). Details are in Entry 10 of the
  collaboration log.
- Not verified: nothing in this plan has been built. Each ticket's "How to test" section is the
  verification for that ticket.
