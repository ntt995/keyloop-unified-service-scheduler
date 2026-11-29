# 0008. Publish the API contract as an OpenAPI document generated from the code

- **Status:** Accepted (2026-11-29)
- **Date:** 2026-11-29
- **Related:** FR-1 to FR-5, NFR-6, NFR-8; ADR 0002, 0003, 0006;
  [`api-contract.md`](../design/api-contract.md) (the contract this document describes)

## Context

ADR 0003 left open "whether to publish an OpenAPI document (a possible new dependency, needs
approval)". Its accepted downside was that "clients rely on the published contract (OpenAPI
document, if approved in Phase 3) rather than generated stubs".

The contract itself is written in [`api-contract.md`](../design/api-contract.md). This ADR
decides only whether there is also a machine-readable OpenAPI document, and how it's produced.
Any option that adds a package is an architectural change under AGENTS.md §4.

Facts checked on 2026-11-29 (sources under Verification):
- ASP.NET Core 10 has no OpenAPI generation in the shared framework. It needs the
  `Microsoft.AspNetCore.OpenApi` package, which serves the document at run time from an endpoint.
  In .NET 10 the default version is OpenAPI 3.1.
- Generating the document at **build time** needs a second package,
  `Microsoft.Extensions.ApiDescription.Server`. It's build tooling only: no framework assets and
  no dependencies. By default it writes the document into the build output, and
  `OpenApiDocumentsDirectory` sends it somewhere else. In .NET 10 build-time output is JSON only.
- Build-time generation "functions by launching the apps entrypoint with a mock server
  implementation … any logic in the apps startup is invoked". The docs suggest skipping code such
  as database registration when the entry assembly is `GetDocument.Insider`. In .NET 10 the
  environment can't be chosen for build-time generation (`OpenApiGenerationEnvironment` arrives in
  .NET 11).
- `Microsoft.AspNetCore.OpenApi` 10.0.15 targets `net10.0` only and depends only on
  `Microsoft.OpenApi (>= 2.13.0 && < 3.0.0)`. On .NET 10, `Microsoft.OpenApi` 2.13.0 uses its
  `net8.0` asset, which has no dependencies. The newest overall versions (11.0.0) target .NET 11
  and pull in `Microsoft.Extensions.*` 11.0.0 and `Microsoft.OpenApi` 3.x. That's the same trap
  ADR 0007 rule 7 records for Npgsql.

## Options considered

### Option A — Markdown contract only
- Pros: no dependency; `api-contract.md` plus the API tests is the whole contract.
- Cons: no machine-readable spec for clients or tools. ADR 0003's downside stays as it is.

### Option B — Markdown plus a hand-written OpenAPI file
- Pros: machine-readable without a dependency.
- Cons: two hand-kept copies of the contract. Nothing checks the YAML against the code, so it
  drifts silently.

### Option C — Generated at run time only (`Microsoft.AspNetCore.OpenApi`)
- Pros: one package, maintained by Microsoft and versioned with ASP.NET Core 10. The document
  comes from the real endpoints, so it can't describe routes that don't exist.
- Cons: the spec exists only while the app runs. Reviewers can't read it in the repo, and contract
  changes don't show in diffs.

### Option D — Generated at run time and at build time, committed (`Microsoft.AspNetCore.OpenApi` + `Microsoft.Extensions.ApiDescription.Server`)
- Pros: everything in C, plus a committed `openapi.json`. Reviewers read it in the PR, and any
  contract change shows up as a diff.
- Cons:
  - Two packages.
  - The build launches the app's entry point, so startup code that needs the database or a
    configured environment must be skipped during generation. Otherwise the build fails or hangs
    without a database.
  - The build rewrites a tracked file, so a forgotten regeneration has to be caught by a check.

Also considered: generating at run time (C) and committing the file from a test that fetches
`/openapi/v1.json` and compares it with the committed copy. That avoids launching the app during
the build, but it needs the ASP.NET Core test host. That's a test dependency the test-strategy
decision hasn't made yet. Not chosen; it remains a fallback if build-time generation proves
fragile (see Consequences).

## Comparison

| Criterion | A | B | C | D |
|---|---|---|---|---|
| Machine-readable contract for clients | No | Yes | Yes (running app) | Yes (repo and running app) |
| Can drift from the code | n/a (tests enforce the Markdown) | **Yes, silently** | No | No, if the regeneration check runs |
| Contract changes visible in review | Markdown only | Yes | No | Yes |
| New packages | 0 | 0 | 1 | 2 (one is build-only) |
| Effect on startup code | None | None | None | Startup must tolerate the build-time launch |
| Reversal cost | — | Low | Low | Low |

## Decision

We choose **Option D**. The human chose it in planning (2026-11-29), over the AI's recommendation
of A.
- The document comes from the endpoints, so it can't drift the way B can.
- It's committed, so contract changes are reviewed as diffs, which C can't offer.
- `api-contract.md` stays the human-readable contract and the source of truth for behaviour. The
  OpenAPI document must agree with it, and a Phase 4 test checks that.

Rules:
1. **Exact pins:** `Microsoft.AspNetCore.OpenApi` **10.0.15** (API project) and
   `Microsoft.Extensions.ApiDescription.Server` **10.0.15** (API project, build-time only).
   `Microsoft.OpenApi` stays transitive. NuGet resolves the lowest version in range, 2.13.0;
   Phase 4 confirms this with `dotnet list package --include-transitive`. No 11.x packages.
2. **OpenAPI 3.1, JSON, one document named `v1`.** It's served at `GET /openapi/v1.json` in every
   environment. It describes only the public contract and there's no authentication (R-1), so
   hiding it hides nothing. The build writes the committed copy to `docs/api/openapi.json`.
3. **Build-time launch is safe by construction.** Startup work that needs the database or runtime
   configuration is skipped when the entry assembly is `GetDocument.Insider`, the pattern the
   docs give. That covers the dealership time-zone check (data-model §9) and the connection
   pool. Endpoint registration and their OpenAPI metadata always run, so the document is complete.
4. **Endpoints declare every response.** Each endpoint declares every status code and body in
   `api-contract.md` §4, so the generated document lists them. It also declares its request type
   and the required `Idempotency-Key` header, because the request is parsed by hand, not bound
   (`api-contract.md` §8). Error responses refer to the contract's single problem schema
   (Problem Details plus `code`, `errors`, `traceId`).
5. **No interactive UI.** Swagger UI and Scalar are further packages, and nothing needs them.

## Consequences

- Positive: clients and tools get a spec that matches the running code; contract changes show in
  PR diffs; ADR 0003's "no compile-time contract" downside is reduced.
- Negative / accepted downsides:
  - Two new packages to keep patched (rule 1).
  - Startup has a code path that behaves differently during generation (rule 3). A mistake there
    either breaks the build or makes the generated document differ from production. The checks
    below cover both.
  - The generated document is only as complete as the endpoint metadata (rule 4). It can't show
    the rules in `api-contract.md` that JSON Schema can't express, such as "every failed reason is
    listed" or the replay semantics. The Markdown stays necessary.
  - The build rewrites a tracked file. A stale committed copy has to be caught by a check, not by
    discipline.
- Cost and difficulty of reversing: low. Removing the two packages and the committed file leaves
  `api-contract.md` intact (Option A). Switching to the test-based commit needs only the test
  host.
- Follow-ups:
  - After acceptance: add both packages to `docs/tooling.md` "Approved libraries", update the ADR
    index, and add a Phase 4 note to the `dotnet-development` skill when it's written (needs
    approval).
  - Phase 3 test-strategy decision: where the regeneration check runs (local script or CI).

## Verification

Checked on 2026-11-29:
- Microsoft Learn:
  - "Generate OpenAPI documents" (aspnetcore-10.0): package, 3.1 default, build-time generation,
    `OpenApiDocumentsDirectory`, entry-point launch and the `GetDocument.Insider` check;
    `OpenApiGenerationEnvironment` is listed for .NET 11+ only.
  - "OpenAPI support in ASP.NET Core API apps" (`ApiDescription.Server`, output defaults to `obj`).
  - "What's new in ASP.NET Core in .NET 10" (YAML only from the endpoint, not at build time).
- nuget.org (via web-fetch subagent): `Microsoft.AspNetCore.OpenApi` 10.0.15 and 11.0.0 and
  their dependencies; `Microsoft.Extensions.ApiDescription.Server` 10.0.15 ("no supported
  framework assets", "no dependencies"); `Microsoft.OpenApi` 2.13.0 assets.
- Not verified: `Microsoft.OpenApi` 2.13.1 (newer, page not read); whether hosted services start
  under the generation mock server (rule 3 doesn't rely on it); exact `dotnet build` behaviour
  with these pins (checked in Phase 4).

Phase 4 checks:
- **Contract agreement:** a test reads the generated `v1` document and asserts that each operation
  lists exactly the status codes in `api-contract.md` §4, with Problem Details bodies on every
  error.
- **Committed copy is current:** after `dotnet build`, `git diff --exit-code docs/api/openapi.json`
  is empty.
- **Build without a database:** `dotnet build` succeeds with no PostgreSQL reachable and no
  connection string set (rule 3).
- **Served document equals committed document:** `GET /openapi/v1.json` from the running app
  matches `docs/api/openapi.json`. This catches a generation-only code path that changed the
  document.
- **Pins:** `dotnet list package --include-transitive` shows the two packages at 10.0.15,
  `Microsoft.OpenApi` 2.x, and no 11.x `Microsoft.*` package.
