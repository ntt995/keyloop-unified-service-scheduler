# T1 — Solution scaffold and local gate

- **Status:** Ready · **Depends on:** T0 · **Touches:** every project (empty shells),
  `global.json`, `Directory.*.props`, `.editorconfig`, `.gitignore`, `scripts/verify.sh`
- **Design refs:** [`code-layout.md`](../design/code-layout.md) §1, §2, §6; ADR
  [0002](../adr/0002-application-platform-dotnet-10.md), [0007](../adr/0007-data-access-dapper-dbup-migration-job.md)
  rule 7, [0009](../adr/0009-test-strategy.md) rules 1, 8, 9, 10

## Goal and why

This ticket gives every later ticket a solution that builds with zero warnings, a test runner that
works, references that the compiler enforces, and one command that judges a change. Without it,
"tests pass" and "no new warnings" (AGENTS.md §6) have nothing to be measured against.

## Scope

**In:**
- The 5 src projects and 5 test projects of code-layout §1, with the references of code-layout §2.
- `global.json` (SDK `10.0.201`, `rollForward: latestFeature`, test runner `Microsoft.Testing.Platform`).
- `Directory.Build.props`: `net10.0`, `Nullable=enable`, `ImplicitUsings=enable`,
  `TreatWarningsAsErrors=true`, `AnalysisLevel=latest-recommended`, `EnforceCodeStyleInBuild=true`.
- `Directory.Packages.props`: `ManagePackageVersionsCentrally=true`, all pins from the
  [global constraints](README.md#2-global-constraints-apply-to-every-ticket). Only the packages a
  project uses get a `PackageReference`.
- `.editorconfig` (dotnet defaults, file-scoped namespaces).
- `.gitignore` gets `bin/` and `obj/`.
- `scripts/verify.sh`.
- `Api/Program.cs`: an empty `WebApplication` that builds and runs, plus `public partial class Program;`.
- `Migrator/Program.cs`: returns 0.

**Out:** any product behaviour, Docker files (T2), OpenAPI packages (T7).

## Implementation notes

- `scripts/verify.sh` (bash, `set -euo pipefail`) runs these steps in order and stops at the first
  failure:
  1. `dotnet restore`
  2. `dotnet format --verify-no-changes`
  3. `dotnet build --no-restore -c Release`
  4. `dotnet test --no-build -c Release`. With `VERIFY_SKIP_INTEGRATION=1` it filters to
     `Category=Unit`, so it runs without Docker.
  5. Pin check: `dotnet list package --include-transitive`, then fail if any line matches
     `Microsoft\.[A-Za-z.]+ +11\.`, or if a pinned package resolves to a different version.
  6. A placeholder line for the T7 OpenAPI diff check (`echo "openapi check: added in T7"`).
- Architecture test (`Domain.Tests/ArchitectureTests.cs`): it loads `typeof(ServiceInterval).Assembly`
  and the Application assembly, and asserts their `GetReferencedAssemblies()` contain no name
  starting with `Npgsql`, `Dapper`, `Microsoft.AspNetCore`, or `Keyloop.Scheduler.` +
  `Persistence|Api|Migrator`.
  - Before T3 exists, use a placeholder `internal static class AssemblyMarker` in each project.
    T3 replaces it.
- Each test project gets one smoke test marked with the right trait, so the runner wiring is proven.
- The MTP `dotnet test` syntax for filtering by trait is checked against
  `dotnet test --help` on SDK 10.0.201. The command goes in this ticket's How to test once known
  (expected: `dotnet test -- --filter-trait "Category=Unit"`).

## Workflow

```mermaid
flowchart LR
  dev[Developer / agent] --> v[scripts/verify.sh]
  v --> r[restore] --> f[format check] --> b[build, warnings = errors] --> t[dotnet test, MTP] --> p[pin check] --> o[openapi check, T7]
  b -- warning --> x[fail]
  t -- failing test --> x
  p -- 11.x or drift --> x
```

## Acceptance criteria

1. **Given** a clean clone with SDK 10.0.201, **when** `scripts/verify.sh` runs, **then** it exits 0.
   The build reports 0 warnings, and every test project runs at least one test. (AGENTS.md §6, NFR-8)
2. **Given** a deliberate unused variable in Domain, **when** building, **then** the build fails
   (warnings are errors).
3. **Given** a `PackageReference` to Npgsql added to Domain or Application, **when** tests run,
   **then** the architecture test fails. (code-layout §2)
4. `dotnet list package --include-transitive` shows no `Microsoft.*` 11.x package, and xunit.v3
   4.0.3, Mvc.Testing 10.0.15 and Testcontainers.PostgreSql 4.17.0 as pinned. (ADR 0009, closes its
   "not verified" items)
5. `dotnet test` runs on Microsoft Testing Platform without `Microsoft.NET.Test.Sdk`. If it can't,
   the ticket stops and ADR 0009 is revised. (ADR 0009 assumption)
6. `.gitignore` excludes `bin/` and `obj/`; `git status` after a build shows no build output.

## Test cases

| ID | Level | Given / When / Then | Traces to | Fails without this change because |
|---|---|---|---|---|
| T1-01 | Unit | Domain assembly references → none of the forbidden names | code-layout §2 | No test exists to catch a forbidden reference |
| T1-02 | Unit | Application assembly references → no Npgsql, Dapper, AspNetCore, Persistence, Api | code-layout §2 | Same |
| T1-03 | Unit/Integration | Smoke test per test project | ADR 0009 rule 1 | Runner wiring unproven |
| T1-04 | Script | `verify.sh` exits non-zero when a `Microsoft.Extensions.Hosting` 11.0.0 reference is added (temporary branch, reverted) | ADR 0007 rule 7 | The pin check doesn't exist |
| T1-05 | Script | `verify.sh` exits non-zero on a format violation | AGENTS.md §6 | The format step doesn't exist |

## Steps

- [ ] `dotnet new sln -n Keyloop.Scheduler`; record whether it creates `.slnx` or `.sln` in code-layout §1.
- [ ] Create the projects (`classlib` ×3, `web` with an empty template for Api, `console` for Migrator, test projects as `classlib` with xunit.v3) and add the references from code-layout §2.
- [ ] Add `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, and the `.gitignore` lines.
- [ ] Write T1-01 and T1-02 and run them: both pass with no forbidden references. Add a temporary Npgsql reference to Domain: T1-01 fails. Revert.
- [ ] Write `scripts/verify.sh`; run T1-04 and T1-05 deliberately, then revert.
- [ ] Run `scripts/verify.sh`: exit 0. Paste the output into the ticket's report.
- [ ] Commit: `USC: T1 solution scaffold and local gate`.

## How to test

```bash
./scripts/verify.sh                       # full gate (Docker running)
VERIFY_SKIP_INTEGRATION=1 ./scripts/verify.sh   # without Docker: unit tests only
dotnet list package --include-transitive | grep -E 'Microsoft\.[A-Za-z.]+ +11\.' && echo "FAIL: 11.x found" || echo "no 11.x"

# Running tests by trait (MTP mode, SDK 10.0.201, xunit.v3 4.0.3). Checked against
# `dotnet test --help` and Microsoft Learn "Migrate from VSTest to Microsoft.Testing.Platform".
dotnet test --solution Keyloop.Scheduler.slnx --no-build -c Release --filter-trait "Category=Unit"
```

`--filter-trait "name=value"` is an xunit.v3 option that `dotnet test` forwards to each test
project. In MTP mode the extra `--` before it is optional (`dotnet test -- --filter-trait ...` also
works). xunit.v3 4.0.3 also accepts the VSTest-style `--filter "Category=Unit"` in MTP mode, and both
select the same 7 tests. The script uses `--filter-trait`. A filter that matches no test in a project
makes that project report "zero tests ran" and exit with code 8, so every test project keeps at
least one test for each trait the script filters on.

Expected: `verify.sh` ends with `ALL CHECKS PASSED` (the script prints this last). The `grep` prints
`no 11.x`.

## Definition of done

- [ ] AC 1–6 hold; T1-01 to T1-05 run, with results recorded.
- [ ] `project-code-review` in a fresh subagent (diff + code-layout + ADR 0009) → no blocking findings.
- [ ] AGENTS.md §8 report; collaboration-log entry, including the solution-format finding and the MTP filter syntax.
