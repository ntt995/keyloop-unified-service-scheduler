# T2 — Database, migrator, Compose and the test fixture

- **Status:** Blocked on T1 · **Depends on:** T1 · **Touches:** `src/Keyloop.Scheduler.Migrator`,
  `deploy/`, `docker-compose.yml`, `.env.example`, `tests/Keyloop.Scheduler.TestSupport`,
  `tests/Keyloop.Scheduler.Persistence.Tests`
- **Design refs:** [`data-model.md`](../design/data-model.md) §3, §7, §8, §11; ADR
  [0005](../adr/0005-concurrency-per-dealership-lock-plus-exclusion-constraints.md) (backstop),
  [0006](../adr/0006-container-based-local-runtime.md),
  [0007](../adr/0007-data-access-dapper-dbup-migration-job.md) Part 2,
  [0009](../adr/0009-test-strategy.md) rule 3; [`code-layout.md`](../design/code-layout.md) §3.5–3.6

## Goal and why

Correctness rests on the database: the exclusion constraints are the backstop for NFR-1, and the
roles give least privilege (NFR-6). This ticket delivers:
- the real schema, roles and seed;
- the one-command local run (NFR-8);
- the shared test fixture that every integration test after this one uses (ADR 0009).

## Scope

**In:**
- `deploy/postgres/01-roles.sh` (data-model §7).
- The migrator: DbUp with the embedded scripts `0001_schema.sql` (data-model §3 verbatim),
  `0002_grants.sql` (§7) and `0003_seed_reference_data.sql` (seed below); one transaction per
  script; `MigrationRunner.Run`.
- `deploy/migrator.Dockerfile`, `deploy/api.Dockerfile` (base `mcr.microsoft.com/dotnet/aspnet:10.0`,
  checked for `/usr/share/zoneinfo`), `docker-compose.yml`, `.env.example`.
- TestSupport: `PostgresFixture`, `SeedIds`, `TestData`, `FakeClock`, `CapturingLoggerProvider`
  (the last two are needed from T4 on, so they're delivered here).
- `[assembly: Parallelization(Mode = ParallelMode.None)]` (`Xunit.v3`, `Xunit.Sdk`) in
  `Persistence.Tests` (ADR 0009 rule 3). The rule's literal form,
  `CollectionBehavior(DisableTestParallelization = true)`, is a CS0619 compile error on xunit.v3
  4.0.3. The intent is unchanged: integration assemblies run one test at a time.
- Persistence.Tests: schema, privilege, seed and backstop tests.

**Out:** C# data access (T4). The API's behaviour: the API container runs the T1 empty app.

## Implementation notes

- **Compose services:**
  - `postgres`: image `postgres:18`; `POSTGRES_DB=scheduler`; init script mounted read-only into
    `/docker-entrypoint-initdb.d/`; named volume; healthcheck `pg_isready -U postgres -d scheduler`.
  - `migrator`: `depends_on: { postgres: { condition: service_healthy } }`, `restart: "no"`,
    `SCHEDULER_OWNER_CONNECTION` built from `.env`.
  - `api`: `depends_on: { migrator: { condition: service_completed_successfully } }`; environment
    `Persistence__ConnectionString` (as `scheduler_app`), `Persistence__LockTimeoutMs=3000`;
    port `8080:8080`.
- **`.env.example`** holds placeholders only: `POSTGRES_PASSWORD=change-me`,
  `SCHEDULER_OWNER_PASSWORD=change-me`, `SCHEDULER_APP_PASSWORD=change-me`.
- **Init script:**
  - creates `scheduler_owner` and `scheduler_app`, with passwords passed as `psql -v` variables,
    never written to files;
  - `REVOKE ALL ON DATABASE scheduler FROM PUBLIC`; grants `CONNECT` to both roles, and `CREATE` to
    the owner (for `btree_gist`);
  - creates schema `scheduler` owned by `scheduler_owner`;
  - `ALTER ROLE … SET search_path = scheduler` for both roles.
- **`PostgresFixture`** (an xUnit v3 assembly fixture):
  - builds `PostgreSqlBuilder` with `postgres:18`, database `scheduler`, the role passwords as
    environment variables, and `WithResourceMapping` of `deploy/postgres/01-roles.sh` to
    `/docker-entrypoint-initdb.d/`;
  - then calls `MigrationRunner.Run(OwnerConnectionString, …)` and asserts the result is 0;
  - `ResetAsync()` runs `TRUNCATE scheduler.appointment` as the owner;
  - `CreateIsolatedDatabaseAsync()` creates a new database on the same server, runs the
    database-level parts of the init script for it, migrates it, and returns its connection strings.
- **`TestData.InsertAppointmentAsync`** takes every column of `appointment` and inserts it as the
  **owner**. It's for arranging state only.

### Seed IDs

Fixed, readable UUIDs (data-model §8). `SeedIds` exposes these names.

| Name | UUID | Facts |
|---|---|---|
| `D1` | `00000000-0000-7000-8000-000000000d01` | `Europe/London`, Mon–Sat (ISO 1–6) 08:00–18:00, lock row |
| `D2` | `00000000-0000-7000-8000-000000000d02` | `Europe/London`, Mon–Sat 08:00–18:00, lock row |
| `D1_B1`, `D1_B2` | `00000000-0000-7000-8000-000000000b11`, `00000000-0000-7000-8000-000000000b12` | bays `B1`, `B2` at D1 |
| `D2_B1` | `00000000-0000-7000-8000-000000000b21` | bay `B1` at D2 |
| `D1_T1` | `00000000-0000-7000-8000-000000000a11` | `T1` at D1: Oil Change, Brake Service |
| `D1_T2`, `D1_T3` | `00000000-0000-7000-8000-000000000a12`, `00000000-0000-7000-8000-000000000a13` | `T2`, `T3` at D1: Oil Change |
| `D2_T1` | `00000000-0000-7000-8000-000000000a21` | `T1` at D2: Oil Change, Brake Service |
| `OilChange` | `00000000-0000-7000-8000-0000000005e1` | code `OIL_CHANGE`, name `Oil Change`, 60 min |
| `BrakeService` | `00000000-0000-7000-8000-0000000005e2` | code `BRAKE_SERVICE`, name `Brake Service`, 120 min |
| `C1`, `C2` | `00000000-0000-7000-8000-000000000c01`, `00000000-0000-7000-8000-000000000c02` | customers |
| `V1` | `00000000-0000-7000-8000-000000000e01` | vehicle of `C1` |
| `V2` | `00000000-0000-7000-8000-000000000e02` | vehicle of `C2` |

Extra customers and vehicles for multi-booking
tests are added by `TestData.AddCustomerWithVehicleAsync`, never by the seed.

## Workflow

```mermaid
sequenceDiagram
  participant U as docker compose up
  participant P as postgres:18
  participant M as migrator (owner)
  participant A as api (scheduler_app)
  U->>P: start (empty volume runs 01-roles.sh once)
  P-->>U: healthy (pg_isready)
  U->>M: start
  M->>P: 0001_schema, 0002_grants, 0003_seed (one tx each, journaled)
  M-->>U: exit 0
  U->>A: start (only after migrator completed successfully)
  Note over M,P: second run: journal shows all applied → "no new scripts", exit 0
```

## Acceptance criteria

1. **Given** an empty volume, **when** `docker compose up -d` runs, **then** the migrator exits 0
   and the API container starts only afterwards (`docker compose ps -a` shows migrator
   `Exited (0)`, api `running`). (V-19, V-50, NFR-8)
2. **Given** a migrated database, **when** the migrator runs again, **then** it applies no script
   and exits 0. (V-19)
3. **Given** the migrator connects as `scheduler_owner` (not a superuser), **then** every script
   applies, including `CREATE EXTENSION btree_gist`. (data-model §11)
4. Every dealership has exactly one `dealership_booking_lock` row, and every `time_zone` resolves
   with `TimeZoneInfo.FindSystemTimeZoneById`. (V-27)
5. As `scheduler_app`: DDL in `scheduler` or `public`, temp tables, `UPDATE`/`DELETE` on
   `appointment`, `UPDATE` on `dealership`, and `FOR UPDATE` on `dealership` are all refused with
   SQLSTATE `42501`. `SELECT … FOR UPDATE` on `dealership_booking_lock`, `SELECT`/`INSERT` on
   `appointment`, and `SELECT` on reference tables are allowed. (V-20)
6. A direct insert overlapping a confirmed appointment on the same bay, technician or vehicle fails
   with `23P01` naming `appointment_bay_no_overlap`, `appointment_technician_no_overlap` or
   `appointment_vehicle_no_overlap`. Adjacent intervals (09–10, 10–11) are accepted. (V-09, I-1,
   I-2, I-7, AC-2)
7. A bay of another dealership, an unqualified technician, a vehicle of another customer, a
   duplicate key, and `start = end` fail naming `appointment_bay_of_dealership_fk`,
   `appointment_technician_qualified_fk`, `appointment_vehicle_of_customer_fk`,
   `appointment_idempotency_key_uq` (`23505`) and `appointment_interval_ck`. (I-3, I-4, I-6)
8. No committed file contains a literal password. `.env.example` has placeholders only. (V-12)
9. The API image contains `/usr/share/zoneinfo/Europe/London`. (Supports V-49. The owner is T9:
   the API starting under Compose with the T6 zone check proves the image has the data)

## Test cases

All are `Category=Integration`, in `Persistence.Tests/Schema/`, unless marked otherwise.

| ID | Given / When / Then | Traces to | Fails without this change because |
|---|---|---|---|
| T2-01 | Fixture migrates an empty DB → `schemaversions` journal has 3 entries | AC 3 | No scripts |
| T2-02 | `MigrationRunner.Run` a second time → returns 0, journal still 3 | AC 2 | No journal / runner |
| T2-03 | `MigrationRunner.Run` with an unreachable host → returns non-zero, no exception escapes | ADR 0007 Part 2 | Errors would crash or return 0 |
| T2-04 | Count lock rows grouped by dealership → each exactly 1, and every dealership present | AC 4 | Seed missing lock rows |
| T2-05 | Every `dealership.time_zone` → `FindSystemTimeZoneById` succeeds | AC 4 | — (guards seed edits) |
| T2-06 | Seed matches `SeedIds` table (bays, technicians, qualifications, durations, hours Mon–Sat, none Sunday) | data-model §8 | Seed wrong |
| T2-07 | Theory over the AC 5 statements as `scheduler_app` → `42501` or success, as listed | AC 5 | Grants too wide |
| T2-08 | Insert B1 09:00–10:00, then B1 09:30–10:30 (other technician, other vehicle) → `23P01` `appointment_bay_no_overlap`; same for technician and vehicle | AC 6, V-09 | Constraints missing |
| T2-09 | B1+T1 09:00–10:00 then B1+T1 10:00–11:00 → both inserted | AC 6, AC-2 | Closed intervals |
| T2-10 | Theory over the AC 7 cases → named constraint and SQLSTATE | AC 7 | FKs/checks missing |
| T2-11 | *Script:* clean volume `docker compose up -d`; `docker compose ps -a`; then `docker compose run --rm migrator` | AC 1, 2 | Compose ordering |
| T2-12 | *Script:* `git grep -nE "(PASSWORD|Password)=[^$]" -- ':!*.md' ':!.env.example'` → no hits | AC 8 | — (review guard) |
| T2-13 | *Script:* `docker compose run --rm --entrypoint ls api /usr/share/zoneinfo/Europe/London` → path printed | AC 9 | Image without tzdata |

## Steps

- [ ] Write `01-roles.sh`, `0001_schema.sql` (copy data-model §3, plus `SET search_path`), `0002_grants.sql`, and `0003_seed_reference_data.sql` from the Seed IDs table.
- [ ] Implement `MigrationRunner.Run`: embedded scripts, `WithTransactionPerScript()`, journal in schema `scheduler`. Confirm the DbUp PostgreSQL entry-point names in the dbup-postgresql repository source (ADR 0007 "not verified") and note them in the report.
- [ ] Implement `PostgresFixture`, `SeedIds` and `TestData`.
- [ ] Write T2-01 to T2-10. Run them: they pass. For each constraint test, comment out the constraint in a scratch copy and check the test fails, then restore.
- [ ] Write the Dockerfiles, `docker-compose.yml` and `.env.example`. Run T2-11 to T2-13.
- [ ] Run `scripts/verify.sh`: exit 0.
- [ ] Commit: `USC: T2 schema, migrator, compose and test fixture`.

## How to test

```bash
cp .env.example .env    # then replace the change-me values locally (never commit .env)
docker compose down -v && docker compose up -d --build
docker compose ps -a                       # migrator: Exited (0); api: running; postgres: healthy
docker compose logs migrator | tail -5     # 3 scripts executed
docker compose run --rm migrator           # "No new scripts need to be executed", exit 0
dotnet test tests/Keyloop.Scheduler.Persistence.Tests -- --filter-trait "Category=Integration"
```

Manual check: `docker compose exec postgres psql -U scheduler_app -d scheduler -c "DROP TABLE scheduler.vehicle"`
→ `ERROR: must be owner of table vehicle`.

## Definition of done

- [ ] AC 1–9 hold; T2-01 to T2-13 run, with results recorded.
- [ ] `project-code-review` in a fresh subagent (diff + data-model + ADR 0005/0006/0007/0009) → no blocking findings.
- [ ] AGENTS.md §8 report, including the observed DbUp method names and the image base used.
