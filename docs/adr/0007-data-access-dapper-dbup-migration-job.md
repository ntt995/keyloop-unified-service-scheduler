# 0007. Data access with Dapper over Npgsql; schema migrations with DbUp in a one-shot Compose job

- **Status:** Accepted (2026-11-28)
- **Date:** 2026-11-28
- **Related:** NFR-1, NFR-2, NFR-3, NFR-6, NFR-8; ADR 0001, 0002, 0004, 0005, 0006;
  [`architecture.md`](../design/architecture.md) §2.2 (Persistence), §3.1, §8

## Context

The AI proposed this ADR. During planning the human chose Dapper over the AI's EF Core
recommendation, and a one-shot migration job over the AI's "migrate at startup" recommendation
([`ai-collaboration.md`](../ai-collaboration.md), Entry 5).

The accepted ADRs leave three Phase 3 follow-ups that this ADR closes:
- ADR 0002 and ADR 0004: choose the data-access library and the migration approach.
- ADR 0005: show how the chosen library **sets Read Committed explicitly** and **sends the
  dealership lock as its own statement**, as the lock protocol requires.

The persistence work is small and fixed by the HLD (`architecture.md` §2.2, §3.1):
- Reference reads: service type, dealership, vehicle-customer link, bays, qualified technicians.
- The booking transaction: lock, under-lock key check, overlapping-appointments query, insert.
- The replay lookup, and get-by-ID with associations.
- Schema with `tstzrange`, `btree_gist` and exclusion constraints (ADR 0004/0005), plus seeded
  reference data (A-10).

Correctness depends on the **exact statements and their order** inside the booking transaction
(ADR 0005). Of all the criteria here, that one matters most.

Facts checked on 2026-11-28 (sources at the end of this ADR):
- EF Core 11.0.0 and Npgsql EF provider 11.0.0 target .NET 11 only. On .NET 10 the EF option
  means EF Core 10.0.x (10.0.15) with provider 10.0.4.
- Npgsql 11.0.0 targets net10.0 but depends on `Microsoft.Extensions.*` 11.0.0. Npgsql 10.0.4
  targets net8.0+ and, for net10.0, depends only on `Microsoft.Extensions.Logging.Abstractions`
  ≥ 10.0.0.
- Dapper 2.1.100 adds `QueryAsync<T>` and `ExecuteAsync` extension methods on `IDbConnection`.
  Each takes an `IDbTransaction? transaction` parameter and has a `CommandDefinition` overload.
  Parameters are passed as objects and sent as real parameters.
- dbup-postgresql 7.0.1 targets net8.0 (and netstandard2.0). Its net8.0 group depends on
  `Npgsql ≥ 10.0.1`. DbUp records executed scripts in a journal table and skips them on later
  runs. It supports no transaction, one transaction per script, or a single transaction, and it
  can load scripts embedded in an assembly.
- `DbConnection.BeginTransactionAsync(IsolationLevel, CancellationToken)` is the standard ADO.NET
  API for starting a transaction at a given isolation level.
- `PostgresException` exposes `SqlState` and `ConstraintName`. SQLSTATE codes (confirmed on the
  version-18 page): `23P01` exclusion_violation, `23505` unique_violation, `55P03`
  lock_not_available.
- An insert that conflicts on a unique index with a row from an uncommitted transaction waits
  for that transaction to finish. It reports a violation only if the other transaction commits
  (PostgreSQL 18, "Index Uniqueness Checks"). The docs don't state the same for exclusion
  constraints. They also don't say which error is reported when one insert breaks both a unique
  and an exclusion constraint.
- `lock_timeout` aborts any statement that waits longer than the limit for a lock. The limit
  applies to each lock acquisition separately, to explicit and implicit locks alike, and the
  default is 0, meaning off. `SET LOCAL` lasts only until the end of the current transaction and
  has no effect outside one. Unitless `lock_timeout` values are milliseconds (all checked on the
  PostgreSQL 18 pages).
- ADO.NET: `DbTransaction.Dispose` "should rollback the transaction", but that behaviour "is
  provider specific, and should not replace calling Rollback" (Microsoft Learn,
  `DbTransaction.Dispose`).
- Npgsql connection defaults: Maximum Pool Size 100, Timeout (to establish a connection) 15 s,
  Command Timeout 30 s. The docs don't say what happens when the pool is exhausted, or which
  exception a command timeout throws.
- Docker Compose `depends_on` supports `condition: service_completed_successfully`: the
  dependency must run to successful completion before the dependent service starts.
- Npgsql reads `timestamptz` as a UTC `DateTime`. Writing a non-UTC `DateTime` as `timestamptz`
  throws an exception. A `DateTimeOffset` must have offset 0.

## Options considered

### Option A — EF Core 10 with the Npgsql EF provider; EF migrations and a migration bundle
- Pros: migrations and seeding are built in. A migration bundle can run as a one-shot job
  without the SDK. EF 9+ takes a database lock while migrating. Range operators translate from
  LINQ (`Overlaps` becomes `&&`). Entity mapping and get-by-ID need little code. Isolation can
  be set through `BeginTransaction(IsolationLevel)`, and `ExecuteSql` sends its own statement.
  Docs can be checked through Microsoft Learn MCP.
- Cons: hidden behaviour on the critical path (change tracking, generated SQL, `SaveChanges`
  batching). A retrying execution strategy doesn't support user-initiated transactions and must
  stay off. I found no Npgsql docs for modelling exclusion constraints natively, so they would be
  raw SQL in migrations anyway, giving two styles. The packages must stay on the 10.0.x line,
  because 11.x needs .NET 11. Database errors arrive wrapped in `DbUpdateException`. The most
  packages of any option: provider, `Design`, and the `dotnet-ef` local tool.

### Option B — Dapper over Npgsql; versioned SQL scripts run by DbUp
- Pros: every statement in the booking transaction is hand-written and visible in one method,
  which is exactly what ADR 0005's protocol talks about. Nothing implicit to switch off: no change
  tracker, no generated SQL, no execution strategy. `PostgresException` reaches the code
  directly. The schema, constraints and seed data are plain SQL files, in one style. Thin
  dependencies.
- Cons: rows are mapped to objects by hand, including the multi-table get-by-ID, so there's
  more code and more tests. SQL strings aren't checked at compile time, so wrong column names
  only show up in integration tests. Migrations need DbUp plus a small migrator program to run
  it. I didn't confirm that Dapper accepts `NpgsqlRange<T>` parameters, so ranges are built in
  SQL (rule 6). Docs are GitHub READMEs and source, not Microsoft Learn.

### Option C — Raw Npgsql (ADO.NET) and SQL scripts with a custom runner
- Pros: no dependency beyond the driver; every statement visible.
- Cons: the most boilerplate (commands, parameters and readers by hand). Migrations need custom
  journaling code, which is written and tested here instead of reused. It gives the same
  visibility as B at a higher code cost.

## Comparison

| Criterion | A: EF Core | B: Dapper + DbUp | C: Raw Npgsql |
|---|---|---|---|
| ADR 0005 protocol visible in code (statements, order) | Partly: lock is explicit, other statements generated | Fully | Fully |
| Hidden behaviour to switch off | Retry strategy, tracking, batching | None | None |
| Migrations and seeding | Built in | DbUp (journal, scripts) | Custom code |
| Exclusion constraints, `btree_gist` | Raw SQL inside migrations | Plain SQL scripts | Plain SQL scripts |
| Mapping code | Least | Moderate | Most |
| SQL checked at compile time | LINQ parts only | No | No |
| Constraint-violation access | Inside `DbUpdateException` | `PostgresException` directly | `PostgresException` directly |
| New packages | EF Core, provider, Design, `dotnet-ef` tool | Dapper, DbUp (dbup-core + dbup-postgresql) | None |
| Version constraint on .NET 10 | Must pin 10.0.x (11.x needs .NET 11) | Npgsql 10.0.4 (see rule 7) | Same as B |
| Docs verifiable | Microsoft Learn + npgsql.org | npgsql.org + GitHub | npgsql.org |

## Decision

### Part 1 — Library: **Option B, Dapper over Npgsql**

Correctness in this system rests on a few statements running in a fixed order under a fixed
isolation level (ADR 0005). Option B puts those statements in plain sight, and there's no
framework behaviour that a later change could switch on and silently break the protocol. A
gives less code but hides the statements that matter most. C gives the same visibility as B
but hand-writes mapping and journaling that Dapper and DbUp already provide.

Rules that carry out the ADR 0005 lock protocol, and the other boundaries:

1. **Isolation set explicitly.** The booking transaction starts with
   `BeginTransactionAsync(IsolationLevel.ReadCommitted, …)` on the `NpgsqlConnection`. It never
   relies on the server or connection default (ADR 0005 rule 1).
2. **One statement per Dapper call, in protocol order.** Within the transaction:
   1. **Set the lock timeout (mandatory)** with `SET LOCAL lock_timeout = <n>`, as the first
      statement after `BEGIN`.
      - `SET LOCAL` lasts only until the transaction ends, whether it commits or rolls back. So
        the setting can't leak onto the pooled connection or into other requests.
      - Outside a transaction block, `SET LOCAL` has no effect. That's why it must run inside
        the transaction from rule 1, never on its own.
      - `<n>` is the configured timeout as an integer number of milliseconds. PostgreSQL reads
        unitless `lock_timeout` values as milliseconds. `SET` takes a literal value, so the
        number is written into the statement. This is the **only** value written into SQL text
        (see rule 5), and it is safe because it is a validated `int` from configuration
        (rule 2a), formatted with the invariant culture, never anything from a request.
   2. Take the dealership lock, as its own `ExecuteAsync`.
   3. Run the under-lock key check, the overlapping-appointments query and the insert, each its
      own call.

   Every call passes the transaction. No multi-statement strings, no lock inside a join,
   sub-query or CTE (ADR 0005 rules 2–3).
2a. **The lock wait is always bounded, and the lock timeout must fire first.** ADR 0005 and
   `architecture.md` §3.2 promise "busy, retry later" (`55P03`) when the lock wait runs out.
   PostgreSQL's default `lock_timeout` is 0, which means no limit. Without step 1, a waiter would
   hold a pooled connection until some other limit stopped it, such as Npgsql's Command Timeout
   (default 30 s), the HTTP request timeout, or a client disconnect. The caller would then get a
   different error than the one promised. Meanwhile a burst at one dealership would tie up
   connections from the pool that **every** dealership shares (Npgsql default maximum: 100),
   which would break ADR 0005's "different dealerships never block each other". Therefore:
   - The lock timeout is required configuration: a positive number of milliseconds. The API
     **fails to start** if it's missing or zero. Hard-coding it is not allowed.
   - It must be **less than** the Npgsql Command Timeout and the HTTP request timeout. The API
     checks this at startup, so `55P03` is always the first limit reached.
   - The values, and the pool size, are set together in the Phase 3 concurrency step. There, the
     pool must hold a full burst (50 waiters, C-16) plus room for other dealerships' traffic. A
     waiter holds its connection for at most the lock timeout.
2b. **Every failure ends the transaction and releases the connection.**
   - The connection and the transaction are both declared with `await using`, so they are
     disposed on every path, including exceptions.
   - On any error inside the booking transaction (`55P03`, `23505`, `23P01`, or anything
     unexpected), the code calls `RollbackAsync` **explicitly** before mapping the error. The
     ADO.NET contract says `Dispose` "should rollback the transaction", but that behaviour "is
     provider specific, and should not replace calling Rollback". So disposal is the safety net,
     not the mechanism.
   - After an error, PostgreSQL has already aborted the transaction. The rollback ends it, so the
     connection goes back to the pool clean: no open transaction, and `lock_timeout` back to its
     default because `SET LOCAL` has ended.
   - If the rollback itself fails (e.g. the connection broke), that failure is logged together
     with the original error and **doesn't replace it**. The caller still gets the outcome for
     the original error, and the broken connection is disposed, not reused.
   - Any second statement that rule 4 needs (the key lookup after a `23505` or `23P01`) runs
     after the rollback, outside the failed transaction.
3. **No automatic retry** anywhere in the booking path. A transient failure is returned to the
   caller, who retries with the same idempotency key (NFR-3, `architecture.md` §6).
4. **Errors are mapped by code and constraint name, and key outcomes take precedence.**
   - One insert can break two constraints at once. Example: two requests share key K and the
     same vehicle, ask for overlapping times at different dealerships, and both pass their local
     checks. The losing insert then conflicts with the unique key **and** the vehicle exclusion
     constraint. PostgreSQL reports only one error, and its docs don't say which. So **the error
     code alone never decides the outcome** when the idempotency key could be involved.
   - **Precedence follows the booking order:** the key is checked (`architecture.md` §3.1, items
     2 and 5) before availability (item 6). So key outcomes beat availability outcomes, which
     matches the key-reuse promise in §3.4.
   - **Mapping:**

     | Error on insert | What Persistence does | Outcome |
     |---|---|---|
     | `23505` on the idempotency key, or `23P01` on the vehicle constraint | Roll back, then look up K again in a new statement, outside the failed transaction | K stored with a different fingerprint → **key-reuse error**. K stored with the same fingerprint → replay the stored appointment (defensive: identical copies share a dealership and are normally caught under the lock). K not stored, after `23P01` vehicle → `VEHICLE_ALREADY_BOOKED`. K not stored, after `23505` → unexpected: log an error, return a generic server error |
     | `23P01` on a bay or technician constraint | Roll back; log an error (protocol bug, ADR 0005) | Generic server error |
     | `55P03` (lock_not_available), raised by the lock statement or any later statement in the transaction | Roll back explicitly and release the connection (rule 2b). Log the outcome `busy`, with the lock-wait time (`architecture.md` §7). Nothing is stored, so a retry with the same key is evaluated again as a new booking | The agreed **retryable busy response**, "busy, retry later". It is never a server error. The exact HTTP status and any retry hint are fixed in the Phase 3 API contract (ADR 0003) |

   - Why the second lookup sees the winner: PostgreSQL documents that an insert conflicting on a
     unique index waits for the other transaction to commit or abort before reporting a
     violation. So by the time `23505` is raised, the winner's row is committed and visible to a
     new statement. The docs don't say the same for exclusion constraints, so for the `23P01`
     path this is an assumption, settled by the deterministic test under Verification.
   - Constraint names are fixed in the data model, and the mapping lives in one place in
     Persistence.
5. **Parameterised SQL only.** Input values are never interpolated or concatenated into SQL
   (NFR-6). The single exception is the `SET LOCAL lock_timeout` value in rule 2, which is a
   validated `int` from configuration, not input. All SQL lives in the Persistence module, and
   the booking transaction is one method.
6. **Ranges are built in SQL.** Start and end go in as UTC parameters, and the SQL builds
   `tstzrange(@start, @end, '[)')`. This avoids depending on Dapper's handling of
   `NpgsqlRange<T>`, which is unverified. Time values are UTC `DateTime` (or `DateTimeOffset`
   with offset 0).
7. **Exact package pins:** Dapper 2.1.100, Npgsql 10.0.4, dbup-postgresql 7.0.1, which brings
   dbup-core with it. Npgsql 10.0.4 is chosen over 11.0.0 because 11.0.0 pulls
   `Microsoft.Extensions.*` 11.0.0 packages into a .NET 10 app. 10.0.4 stays aligned with the
   .NET 10 shared framework and satisfies dbup-postgresql's `Npgsql ≥ 10.0.1`. Any upgrade goes
   through review.

### Part 2 — Migrations: **DbUp in a one-shot Compose job, with separate database roles**

- **Scripts:** numbered, forward-only SQL files (schema, constraints, extension, grants, seed),
  embedded in a small **migrator** console project. DbUp's journal table skips scripts that have
  already run. Transaction mode: one transaction per script, so a failed script leaves the
  journal and schema consistent.
- **Run:** the migrator is a Compose service that runs once and exits. The API service declares
  `depends_on: { migrator: { condition: service_completed_successfully } }`, so
  `docker compose up` stays one command (NFR-8) and the API never starts against an old schema.
- **Least privilege:** the migrator connects as the schema owner. The API connects as a role that
  can only read and write data, with no DDL rights. Both credentials come from the git-ignored
  `.env` (ADR 0006, AGENTS.md §9). How the API role is created and granted is set in the
  data-model step.

Two ways to package the migrator were considered:
- (a) **A separate migrator project and image (chosen).** DbUp and the DDL scripts never ship in
  the API image, and the API process can't run migrations even by mistake. Cost: one more small
  project and image.
- (b) The API image started with a `migrate` argument. One build artifact, but the API binary
  then carries DbUp and the DDL scripts.

**Relation to accepted ADRs:** ADR 0001 and ADR 0006 describe the system as two containers (API
and PostgreSQL). This ADR adds a third, **short-lived** container that serves no requests and
holds no domain logic. It **extends** both ADRs and supersedes neither: there is still one
request-serving deployable and one datastore, and Compose is still the runtime.
`architecture.md` §8 is updated after this ADR is accepted.

## Consequences

- Positive: the lock protocol can be checked by reading one method. The schema is plain,
  reviewable SQL. The API runs with least privilege. SQL files can move to another migration
  tool without rewriting them.
- Negative / accepted downsides:
  - More hand-written mapping code than EF, especially for get-by-ID.
  - SQL isn't checked at compile time; integration tests against real PostgreSQL are the only
    check. This raises the importance of the test strategy ADR.
  - A third container and a second .NET project.
  - DbUp's docs don't show the PostgreSQL entry-point method names. They are confirmed from the
    dbup-postgresql repository when the migrator is written.
- Cost and difficulty of reversing: low to medium. The SQL scripts and constraint names survive a
  change of tool. Moving to EF Core later would mean adding a model and mapping, and the
  hand-written booking SQL could stay as raw SQL.
- Follow-ups:
  - After acceptance: update `docs/tooling.md` (Dapper, Npgsql, DbUp) and `architecture.md` §8
    (migrator container); add the `dotnet-development` and `database-design` skills (AGENTS.md
    §10, each needs approval).
  - Phase 3: the data model sets the table and constraint names used by rule 4, and how the API
    role is created. The concurrency step sets the lock statement, the lock timeout, the Command
    Timeout, the HTTP request timeout and the pool size, within the limits in rule 2a.
    The test-strategy ADR sets how tests get a real PostgreSQL.
  - Add the lock-protocol checks (rules 1–3) to `project-code-review` (skill change, needs
    approval).

## Verification

Phase 4 tests and checks:
- **Lock timeout always applies:** inside the booking transaction, `SHOW lock_timeout` returns
  the configured value. Afterwards, on the same pooled connection, it's back to the server
  default (`SET LOCAL` ended with the transaction). The API refuses to start when the lock
  timeout is missing, zero, or not less than the Command Timeout and HTTP timeout.
- **Integration test: lock contention and timeout** (real PostgreSQL, API under test with a
  short lock timeout, e.g. 500 ms, and a small pool, so exhaustion would show):
  1. *Contention resolves within the timeout:* a test transaction holds dealership D1's lock and
     releases it after half the timeout. One booking for D1 waits, then succeeds. Its logged
     lock-wait time is greater than 0 and less than the timeout.
  2. *Timeout gives the busy response:* the test transaction holds D1's lock for longer than the
     timeout. A booking for D1 returns the agreed busy response after roughly the lock timeout
     (between the timeout and the timeout plus a small margin). It never returns a server
     error, a command timeout or a validation error. Its outcome log says `busy`, and no
     appointment row exists for its key.
  3. *Burst at one dealership doesn't touch others:* while D1 is held, send more bookings for D1
     than the pool has connections. Every one gets the busy response. A booking for dealership
     D2 sent during the burst succeeds, with a lock-wait time of about 0.
  4. *Rollback and connection release:* after step 3, release D1. Check `pg_stat_activity` for
     the API's role: no connection is `idle in transaction`, and the connection count returns
     to its value before the burst (within the pool size). A booking for D1 now succeeds on a
     reused connection, and inside it `SHOW lock_timeout` shows the configured value again,
     proving each transaction sets it afresh.
  5. *Retry after busy:* the request from step 2, retried with the same idempotency key after
     the hold ends, is evaluated as a new booking and is confirmed (Q-1, Option A: nothing was
     stored for the busy attempt).
- **Isolation is explicit:** inside the booking transaction, `SHOW transaction_isolation` returns
  `read committed`, including on a connection whose default isolation level is set to
  `repeatable read`.
- **Lock protocol:** the deterministic two-transaction test in ADR 0005 passes. AC-7 (50 parallel
  requests) gives exactly one confirmation and 49 availability rejections, with no `23P01`.
- **Error mapping:** one integration test per mapped code: `23P01` vehicle, `23505` key reuse,
  `55P03` lock timeout (forced with a held lock and a short timeout).
- **Double violation (deterministic, two transactions):** T1 (dealership D1) inserts an
  appointment with key K and vehicle V, and keeps its transaction open. T2 (dealership D2) books
  with the same K, the same V, an overlapping interval and a different payload, and reaches the
  insert. T1 commits within the lock timeout (otherwise T2 correctly gets "busy", because
  `lock_timeout` also bounds implicit lock waits). T2 must return the **key-reuse error**, never `VEHICLE_ALREADY_BOOKED` and
  never a server error. Run it with the two constraints created in both orders, so the result
  doesn't depend on which error PostgreSQL raises first. A control case (same V, different K)
  must return `VEHICLE_ALREADY_BOOKED`.
- **Migrations:** from a clean volume, `docker compose up` runs the migrator, which exits 0, and
  the API starts after it. Running the migrator again applies nothing.
- **Least privilege:** a DDL statement run as the API role fails with a permission error.
- **Review check:** no SQL built from input by concatenation or interpolation (rule 5).
- **Review check:** the booking method sets `SET LOCAL lock_timeout` first inside the
  transaction, uses `await using` for the connection and the transaction, and calls
  `RollbackAsync` explicitly on every error path before mapping the error (rules 2, 2b).

## Sources (checked 2026-11-28)

- nuget.org: Npgsql.EntityFrameworkCore.PostgreSQL 11.0.0 and 10.0.4; Microsoft.EntityFrameworkCore
  11.0.0 and 10.0.15; Npgsql 11.0.0 and 10.0.4; Dapper 2.1.100; dbup-postgresql 7.0.1.
- Dapper: <https://github.com/DapperLib/Dapper> (README) and `Dapper/SqlMapper.Async.cs` (async
  signatures).
- DbUp: <https://dbup.readthedocs.io/en/latest/> (embedded scripts),
  `/more-info/journaling/`, `/more-info/transactions/`, `/supported-databases/`;
  <https://github.com/DbUp/DbUp> (dbup-postgresql package).
- Npgsql: <https://www.npgsql.org/doc/api/Npgsql.PostgresException.html>,
  <https://www.npgsql.org/doc/types/datetime.html>, <https://www.npgsql.org/efcore/mapping/range.html>.
- .NET: <https://learn.microsoft.com/dotnet/api/system.data.common.dbconnection.begintransactionasync>,
  <https://learn.microsoft.com/dotnet/api/system.data.common.dbtransaction.dispose>.
- EF Core: <https://learn.microsoft.com/ef/core/managing-schemas/migrations/applying>,
  <https://learn.microsoft.com/ef/core/miscellaneous/connection-resiliency>,
  `RelationalDatabaseFacadeExtensions.ExecuteSql` API reference.
- PostgreSQL (the "current" pages, which show version 19; ADR 0004 pins 18):
  <https://www.postgresql.org/docs/current/errcodes-appendix.html>,
  <https://www.postgresql.org/docs/current/runtime-config-client.html>,
  <https://www.postgresql.org/docs/current/sql-set.html>. Version-18 pages:
  <https://www.postgresql.org/docs/18/index-unique-checks.html>,
  <https://www.postgresql.org/docs/18/sql-createtable.html> (EXCLUDE),
  <https://www.postgresql.org/docs/18/errcodes-appendix.html>,
  <https://www.postgresql.org/docs/18/runtime-config-client.html>,
  <https://www.postgresql.org/docs/18/sql-set.html>.
- Npgsql connection parameters: <https://www.npgsql.org/doc/connection-string-parameters.html>.
- Docker Compose: <https://docs.docker.com/reference/compose-file/workload-spec/> (`depends_on`).

---

### Assumptions
- The SQLSTATE codes and the `lock_timeout` and `SET LOCAL` behaviours are as
  cited for PostgreSQL 18 — status: confirmed (version-18 pages read 2026-11-28)
- `lock_timeout` also bounds the wait on another transaction during a unique or exclusion check.
  The docs say it applies to implicit locks but don't name these checks — status: open (the
  double-violation test exercises it)
- An exclusion-constraint check that conflicts with an uncommitted row waits for that
  transaction to finish, as unique checks are documented to do. Rule 4's second key lookup
  relies on this — status: open (settled by the double-violation test; if it fails, rule 4 needs
  a different approach before Phase 4 continues)
- Npgsql's `BeginTransactionAsync(IsolationLevel.ReadCommitted)` really starts the transaction at
  Read Committed. The npgsql.org transactions page returned 404, so this rests on the ADO.NET
  contract — status: open (the `SHOW transaction_isolation` test confirms it)
- The installed Docker Compose supports `service_completed_successfully` — status: open (checked
  by the first `docker compose up`)

### Risks
- **Hand-written SQL drifts from the schema** — medium likelihood, medium impact. Mitigation:
  integration tests run every query against a database built by the real migration scripts.
- **A later change folds the lock into a combined statement** — low likelihood, high impact
  (ADR 0005). Mitigation: rule 2, the two-transaction test, and the code-review check.
- **Pool exhaustion across dealerships during a burst** — medium likelihood if unsized, high
  impact (breaks ADR 0005's isolation between dealerships). Mitigation: rule 2a's mandatory,
  bounded lock timeout, and pool size set with the timeout in the concurrency step. The
  "busy, and other dealerships unaffected" test checks it.
- **Package pin drift** (e.g. an automated bump to Npgsql 11) — low likelihood, medium impact.
  Mitigation: exact pins (rule 7), with upgrades only through review.

### Verification
- Ran: official-source checks listed under Sources (nuget.org, GitHub, DbUp docs, npgsql.org,
  Microsoft Learn MCP, postgresql.org, docs.docker.com) → facts in Context. Not found or failed:
  native exclusion-constraint modelling in the Npgsql EF docs; Dapper `NpgsqlRange<T>` parameter
  support; DbUp PostgreSQL entry-point names; npgsql.org transactions page (404). Each gap is
  either worked around (rule 6) or recorded as an assumption.
- Checked against ADR 0005: rules 1–3 map one-to-one onto its lock-protocol rules. Rule 2a makes
  its "lock waiting is bounded by a lock timeout" mandatory in code and configuration (the first
  draft wrongly made it optional). Rule 4
  narrows ADR 0005's sentence "a `23P01` on the vehicle constraint is reported as
  `VEHICLE_ALREADY_BOOKED`": when key K is already stored, the key-reuse error takes precedence,
  as promised in `architecture.md` §3.4. The human decided (2026-11-28) to record this
  narrowing here rather than supersede ADR 0005, whose decision (lock plus constraints) is
  unchanged. ADR 0005 is not edited.
- `architecture.md` §3.2 insert rows were amended (human-approved, 2026-11-28) to cover the
  double-violation case and link to rule 4.
- Not verified: nothing is built yet, so no package restore, compile or test run was possible.
  The Phase 4 checks above cover it.
