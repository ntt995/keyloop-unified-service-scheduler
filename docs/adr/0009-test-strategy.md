# 0009. Test strategy: xUnit v3 on Microsoft Testing Platform, WebApplicationFactory, Testcontainers PostgreSQL

- **Status:** Accepted (2026-11-29)
- **Date:** 2026-11-29
- **Deciders:** human (choices made in planning, 2026-11-29); proposed by AI
- **Related:** NFR-1, NFR-2, NFR-4, NFR-7, NFR-8; ADR 0002, 0004, 0005, 0006, 0007, 0008;
  [`code-layout.md`](../design/code-layout.md); [`docs/plan/`](../plan/README.md)

## Context

Several accepted documents leave "how tests run" to this decision:
- ADR 0002 follow-up: the test strategy and tooling ADR.
- ADR 0006 follow-up: how integration tests get a datastore.
- ADR 0007: SQL isn't checked at compile time, so tests against real PostgreSQL built by the real
  migration scripts are the only check. It also asks how tests get a real PostgreSQL.
- ADR 0008 follow-up: where the OpenAPI regeneration check runs.
- data-model §8: how load-test volume data is generated.
- api-contract §10: the test host, real PostgreSQL, and how the clock is set.

What the tests must do (from the design, not new requirements):
- Run the booking transaction against **real PostgreSQL 18**: exclusion constraints, `lock_timeout`,
  `FOR UPDATE`, two-session interleavings (ADR 0005 and 0007 Verification; data-model §12).
- Drive the **HTTP contract** in process with a controllable clock (NFR-8, api-contract §10) and
  readable logs (NFR-7).
- Run 50 requests in parallel and measure latency (AC-7, NFR-4).
- Run with `dotnet test` and Docker only (NFR-8). There's no CI remote, so a local script is the
  gate.

Facts checked on 2026-11-29 (sources under Verification):
- **.NET 10 SDK:** `dotnet test` natively supports Microsoft Testing Platform (MTP) when
  `global.json` sets `"test": { "runner": "Microsoft.Testing.Platform" }`. It needs MTP 1.7 or
  later. VSTest is still the default.
- **xunit.v3 4.0.3** (Apache-2.0) targets net8.0 and net472, and is compatible with net10.0. It
  depends on `xunit.v3.mtp-v2` (= 4.0.3), which brings `xunit.v3.core.mtp-v2`, `xunit.v3.assert` and
  `xunit.analyzers`. `Microsoft.Testing.Platform` 2.5.3 (the latest; 2.5.2 and older are marked
  deprecated) has no dependencies outside the BCL. No `Microsoft.Extensions.*` dependency appears on
  these pages.
- **Microsoft.AspNetCore.Mvc.Testing:** 10.0.15 targets net10.0. It depends on
  `Microsoft.AspNetCore.TestHost`, `Microsoft.Extensions.DependencyModel` and
  `Microsoft.Extensions.Hosting`, each ≥ 10.0.15. **11.0.0 targets net11.0 and needs those packages
  at ≥ 11.0.0.** It's the same trap as Npgsql 11 (ADR 0007 rule 7).
- **Testcontainers.PostgreSql 4.17.0** (MIT) has net8.0, net9.0 and net10.0 groups and depends on
  `Testcontainers` ≥ 4.17.0. That package depends on `Docker.DotNet.Enhanced`,
  `Docker.DotNet.Enhanced.X509`, `Microsoft.Extensions.Logging.Abstractions` (≥ 8.0.3), `SharpZipLib`
  and `SSH.NET`.
- **WebApplicationFactory:** Microsoft Learn shows `WebApplicationFactory<TEntryPoint>` with
  `ConfigureWebHost` / `ConfigureTestServices` to replace services per test. A minimal-API
  `Program` is internal by default. The docs show `public partial class Program { }` to expose it.
- `System.TimeProvider` is part of the .NET base library (since .NET 8). Test doubles can derive
  from it.

## Options considered

The human chose each part in planning. The options below are the ones that were presented.

### Test framework
- **A1 — xUnit v3 (on MTP).** Most common pairing with WebApplicationFactory in the ASP.NET Core
  docs. Collection fixtures share one PostgreSQL container across a test assembly.
- A2 — NUnit. Equally capable, and slightly less common in ASP.NET Core samples.
- A3 — MSTest. Microsoft's own framework, and the least idiomatic in ASP.NET Core integration
  samples.

### How tests get PostgreSQL
- **B1 — Testcontainers.** Each test run starts a throwaway `postgres:18`, mounts the real
  `01-roles.sh`, and runs the real migrations as `scheduler_owner`. `dotnet test` is
  self-contained and never touches the developer's Compose database. Cost: one more test dependency
  with several transitive packages.
- B2 — The Compose database. No library, but tests depend on a stack started by hand, share state
  with developer data, and need hand-written reset code.

### API test host
- **C1 — WebApplicationFactory (in process).** Services can be replaced per test (clock, options,
  logger provider). Fast, and no container image build is needed for API tests.
- C2 — Black-box against the API container. Closest to production, but there's no clock control
  (NFR-8) and logs are hard to read. Kept only for the hand-off smoke check (ADR 0006).

### Clock
- **D1 — `TimeProvider` plus a hand-written test double** (`FakeClock : TimeProvider`, about
  10 lines). No package.
- D2 — `Microsoft.Extensions.TimeProvider.Testing` (`FakeTimeProvider`). One more package for
  something only `GetUtcNow()` needs.

### Latency (NFR-4)
- **E1 — Measured inside integration tests.** AC-7 burst timings plus a timed sequence of single
  bookings and reads; percentiles computed in the test and written to the results file. NFR-4 allows
  "timing in integration tests".
- E2 — A load tool (k6, NBomber). It needs a new tool approval and gives more realistic load, but
  nothing at this scale requires it (capacity §2.2).

## Comparison

| Criterion | Chosen (A1, B1, C1, D1, E1) | Main alternative |
|---|---|---|
| Real PostgreSQL behaviour (ADR 0005/0007 tests) | Yes, the real image, roles and scripts | B2: yes, but shared state |
| NFR-8 `dotnet test` with Docker only | Yes | B2: needs `docker compose up` first |
| Clock control for API tests | Yes (DI replacement) | C2: no |
| New test packages | xunit.v3, Mvc.Testing, Testcontainers.PostgreSql | D2/E2: more |
| .NET 10 alignment | All pins checked: no package needs .NET 11 or `Microsoft.Extensions.*` 11 | Mvc.Testing 11.0.0 would |

## Decision

1. **xUnit v3 on Microsoft Testing Platform.** `global.json` selects
   `"test": { "runner": "Microsoft.Testing.Platform" }`. Test projects reference `xunit.v3`
   **4.0.3**. `Microsoft.NET.Test.Sdk` and `xunit.runner.visualstudio` are **not** referenced,
   because they are only needed for VSTest. If an IDE needs them, adding them is a review item, not
   a default. The assertions are xUnit's own; no assertion library is used.
2. **WebApplicationFactory** from `Microsoft.AspNetCore.Mvc.Testing` **10.0.15** for API tests.
   `Program` is exposed with `public partial class Program;` in the Api project.
3. **Testcontainers** via `Testcontainers.PostgreSql` **4.17.0**. One `postgres:18` container per
   test assembly, shared through an xUnit assembly fixture:
   - It starts with `deploy/postgres/01-roles.sh` mounted into `/docker-entrypoint-initdb.d/`, so
     the roles are the real ones.
   - The fixture runs the **migrator's own runner** (the same embedded scripts) as `scheduler_owner`.
   - Tests connect as `scheduler_app`, unless a test needs the owner (arranging data, faults).
   - Tests reset by truncating `appointment` as the owner. Reference data is read-only (A-10).
   - Tests that change the schema or role settings (constraint-order runs, missing lock row, role
     default isolation) use **their own database** created by the fixture. They never use the
     shared one.
   - **Integration assemblies run their tests one at a time**
     (`[assembly: CollectionBehavior(DisableTestParallelization = true)]` in `Persistence.Tests`
     and `Api.Tests`). They share one database, one reset and one `FakeClock`, so parallel classes
     would collide. Parallelism *inside* a test (the T8 bursts) is unaffected. Unit assemblies keep
     xUnit's default parallelism.
4. **Clock:** production code reads time only through `TimeProvider`. Tests use
   `FakeClock : TimeProvider` from the `Keyloop.Scheduler.TestSupport` project.
5. **Logs in tests:** a capturing `ILoggerProvider` in TestSupport records structured state
   (message template, properties, level, trace ID). That's how NFR-7 assertions are made.
6. **Latency (NFR-4):** measured inside the T8 integration tests (E1) and written to
   `docs/verification/test-results.md` with the machine description. The numbers are evidence for
   this machine, not a production guarantee.
7. **Volume data** for query plans and storage (data-model §12) is generated by a T9 test fixture as
   `scheduler_owner` with `generate_series` SQL. Migrations never contain it.
8. **One local gate instead of CI:** `scripts/verify.sh` runs restore, `dotnet format
   --verify-no-changes`, build (warnings as errors), all tests, the OpenAPI regeneration check
   (`git diff --exit-code docs/api/openapi.json`, ADR 0008) and the package-pin check
   (`dotnet list package --include-transitive`: no `Microsoft.*` 11.x). It exits non-zero on the
   first failure.
9. **Test categories** (xUnit traits) so subsets can be run: `Category=Unit` (no Docker),
   `Category=Integration` (Testcontainers), `Category=Concurrency` (slow, T8), `Category=Volume`
   (T9, opt-in).
10. **Exact pins** go in `Directory.Packages.props`, with central package management. Upgrades go
    through review, as ADR 0007 rule 7 requires.

## Consequences

- Positive:
  - Every integration test runs on the engine, roles and scripts that production uses.
  - API tests control time and read logs.
  - One command (`scripts/verify.sh`) gives the whole verdict.
- Negative / accepted downsides:
  - Docker must be running for integration tests (already required by ADR 0006).
  - The first run pulls the `postgres:18` image.
  - Testcontainers brings several transitive packages (SSH.NET, SharpZipLib, Docker.DotNet.Enhanced)
    into the test projects only. They never ship in the API image.
  - MTP mode changes some `dotnet test` options compared with VSTest. The how-to-test steps in each
    ticket use MTP syntax.
  - Latency numbers come from a developer laptop.
- Cost and difficulty of reversing: low. Fixtures sit behind TestSupport. Switching framework or
  database provisioning touches the test projects only.
- Follow-ups:
  - After acceptance: add the three packages to `docs/tooling.md` "Approved libraries"; add the
    `testing` skill (AGENTS.md §10, needs approval); add `bin/` and `obj/` to `.gitignore` in T1.
  - Before T1: confirm the transitive closure with `dotnet list package --include-transitive`
    (T1 acceptance criterion).

## Verification

Checked on 2026-11-29:
- Microsoft Learn: "What's new in the SDK and tooling for .NET 10" (MTP in `dotnet test`); "dotnet
  test" (runner selection, MTP 1.7 minimum); "Testing with dotnet test" (MTP mode needs neither
  `TestingPlatformDotnetTestSupport` nor `--`); "Integration tests in ASP.NET Core"
  (WebApplicationFactory, `ConfigureTestServices`, custom factories); "Test ASP.NET Core MVC apps"
  (`public partial class Program`).
- nuget.org, through a web-fetch subagent: `xunit.v3` 4.0.3, `xunit.v3.mtp-v2` 4.0.3,
  `xunit.runner.visualstudio` 4.0.1, `Microsoft.NET.Test.Sdk` 18.12.0,
  `Microsoft.AspNetCore.Mvc.Testing` 10.0.15 and 11.0.0, `Testcontainers.PostgreSql` 4.17.0,
  `Testcontainers` 4.17.0, `Microsoft.Testing.Platform` 2.5.3.
- Not verified:
  - the dependencies of `xunit.v3.core.mtp-v2` (page not fetched), and so which
    `Microsoft.Testing.Platform` version is actually resolved;
  - the transitive dependencies of `Docker.DotNet.Enhanced` and `SSH.NET`;
  - whether the IDE in use runs MTP tests without `xunit.runner.visualstudio`.

  Each is checked in T1 with `dotnet list package --include-transitive` and a first `dotnet test`.

---

### Assumptions
- MTP mode in .NET SDK 10.0.201 works with xunit.v3 4.0.3 with no VSTest packages — status: open
  (T1 first `dotnet test`)
- Testcontainers can mount the init script and reach Docker 29.9.3 on the dev machine — status: open
  (T2 fixture)
- One shared container per test assembly is fast enough. Truncating `appointment` between tests
  isolates them, because reference data is read-only — status: open (T2/T4)

### Risks
- **Transitive pull of 11.x packages:** low likelihood, medium impact. Mitigation: exact pins, and
  the pin check in `verify.sh`.
- **Flaky timing assertions** (lock-wait, latency): medium likelihood, medium impact. Mitigation:
  assert bounds with margins taken from the design (e.g. lock timeout plus a margin), use
  deterministic two-session tests (held locks) instead of sleeps where possible, and record raw
  numbers.
- **Docker not running gives a confusing failure:** medium likelihood, low impact. Mitigation: the
  fixture fails fast with a clear message; unit tests (`Category=Unit`) run without Docker.
