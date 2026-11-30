# T7 — OpenAPI document (ADR 0008)

- **Status:** Implemented and independently reviewed; awaiting human acceptance (2026-11-30). See
  [Implementation record](#implementation-record) · **Depends on:** T6 (endpoints exist); ADR 0008 accepted (T0) ·
  **Touches:** `src/Keyloop.Scheduler.Api`, `tests/Keyloop.Scheduler.Api.Tests`, `docs/api/openapi.json`,
  `scripts/verify.sh`
- **Design refs:** ADR [0008](../adr/0008-openapi-document-generation.md) rules 1–5 and Phase 4
  checks; [`api-contract.md`](../design/api-contract.md) §4, §5, §8;
  [`code-layout.md`](../design/code-layout.md) §3.4

## Goal and why

Clients and reviewers get a machine-readable contract that **can't drift** from the code. It's
generated from the endpoints, committed so changes show in diffs, and checked against
`api-contract.md` by a test.

## Scope

**In:**
- The two packages at 10.0.15; `AddOpenApi("v1")` (OpenAPI 3.1, the .NET 10 default);
  `MapOpenApi()` → `GET /openapi/v1.json`.
- Endpoint metadata for every status (contract §4); `Accepts<CreateAppointmentRequest>`.
- An operation transformer adding the required `Idempotency-Key` header on the POST.
- One problem schema `KeyloopProblem` on every error response.
- The `GetDocument.Insider` skip; build-time generation to `docs/api/openapi.json`.
- The OpenAPI step in `verify.sh`.

**Out:** Swagger UI or Scalar (ADR 0008 rule 5).

## Implementation notes

- **Project properties** (Microsoft Learn, "Generate OpenAPI documents", checked 2026-11-29):
  - `OpenApiGenerateDocumentsOnBuild=true`;
  - `OpenApiDocumentsDirectory=$(MSBuildProjectDirectory)/../../docs/api`;
  - `OpenApiGenerateDocumentsOptions=--file-name openapi --document-name v1`.

  Confirm that the file lands as `docs/api/openapi.json`.
- **Metadata, per contract §4:**
  - POST: `.Produces<AppointmentResponse>(201)`, plus `.ProducesProblem`-style declarations that
    point at `KeyloopProblem` for 400, 409, 415, 422, 500 and 503;
  - GET: `.Produces<AppointmentResponse>(200)`, plus `KeyloopProblem` for 400, 404 and 500.

  Use `.Produces<KeyloopProblem>(status, "application/problem+json")`, not `ProducesProblem`, so the
  generic `ProblemDetails` schema never appears (contract §8).
- **Build-time skip** (ADR 0008 rule 3, code-layout §3.4): one `if (isGetDocument)` around
  `AddPersistence`, the options validation (`ValidateTimeouts`, `ValidateOnStart`) and the
  `TimeZoneStartupCheck` registration. At build time there's no configuration, so validation would
  fail the build. Application services that need the ports are registered with
  stand-ins in that branch, so the host can build. Endpoint mapping always runs.
- **`verify.sh`:** replace the T1 placeholder with
  `git diff --exit-code docs/api/openapi.json || { echo "openapi.json is stale: commit the regenerated file"; exit 1; }`.
  It runs after the build. Also run `dotnet build` with no `Persistence__ConnectionString` set and no
  database reachable (V-24).

## Workflow

```mermaid
flowchart LR
  b[dotnet build] --> g[GetDocument.Insider launches Program]
  g --> s{entry assembly = GetDocument.Insider?}
  s -- yes --> k[skip DB registration + time-zone check]
  k --> e[map endpoints + metadata] --> d[write docs/api/openapi.json]
  d --> v[verify.sh: git diff --exit-code]
  r[running app] --> m[GET /openapi/v1.json] --> t[test: served == committed]
```

## Acceptance criteria

1. `dotnet build` writes `docs/api/openapi.json` (OpenAPI 3.1, document `v1`) with no database
   reachable and no connection string. (V-24, ADR 0008 rules 2–3)
2. After a build, `git diff --exit-code docs/api/openapi.json` is clean. (V-23)
3. Contract agreement: each operation lists exactly the statuses in contract §4. The request
   properties equal the contract §2.2 fields. `Idempotency-Key` is a required header on the POST.
   The Appointment schema has exactly the contract §3.2 fields. Every error response refers to
   `KeyloopProblem` (`type`, `title`, `status`, `detail`, `code`, `errors[{code, field?}]`, `traceId`).
   (V-22)
4. `GET /openapi/v1.json` from the running app equals the committed file (semantic JSON
   equality). (V-25)
5. `dotnet list package --include-transitive` shows both packages at 10.0.15, `Microsoft.OpenApi`
   2.x, and no `Microsoft.*` 11.x. (V-26)

## Test cases

| ID | Level | Given / When / Then | Traces to | Fails without because |
|---|---|---|---|---|
| T7-01 | Integration | Read the committed `docs/api/openapi.json` → `openapi` starts with `3.1`; paths `/appointments` (post) and `/appointments/{id}` (get) only | AC 1, 3 | — |
| T7-02 | Integration | POST responses = {201, 400, 409, 415, 422, 500, 503}; GET = {200, 400, 404, 500} | AC 3 | Undeclared statuses |
| T7-03 | Integration | POST parameters include `Idempotency-Key`, `in: header`, `required: true`; request body schema properties = {customerId, vehicleId, serviceTypeId, dealershipId, startAt} | AC 3 | Header missing (body parsed by hand) |
| T7-04 | Integration | Appointment schema properties = the contract §3.2 fields; every 4xx/5xx refers to the `KeyloopProblem` schema; no generic `ProblemDetails` schema present | AC 3 | `ProducesProblem` used |
| T7-05 | Integration | `GET /openapi/v1.json` via `KeyloopApiFactory` → `JsonNode.DeepEquals` with the committed file | AC 4 | Generation-only branch changed the document |
| T7-06 | Script | `env -u Persistence__ConnectionString dotnet build -c Release` with Docker stopped → succeeds and writes the file | AC 1 | DB work at startup during the build |
| T7-07 | Script | Edit a `.Produces` status, build, then `git diff --exit-code docs/api/openapi.json` → exit 1; revert | AC 2 | No staleness check |
| T7-08 | Script | `dotnet list package --include-transitive \| grep -E "AspNetCore.OpenApi\|ApiDescription.Server\|Microsoft.OpenApi"` → 10.0.15, 10.0.15, 2.x; and `\| grep -E 'Microsoft\.[A-Za-z.]+ +11\.'` → no lines | AC 5 | — |
| T7-09 | Integration | After the metadata is added, re-run T6-13: `text/plain` POST → still `415 UNSUPPORTED_MEDIA_TYPE` in contract shape | contract §4 | `Accepts` metadata makes routing return a bare 415 |

## Steps

- [x] Add the two pins to `Directory.Packages.props` and reference them from Api; set the three MSBuild properties.
- [x] Write T7-01 to T7-05 against an empty or missing file, and run them: they fail.
- [x] Add `AddOpenApi`/`MapOpenApi`, the metadata, the header transformer and the build-time skip. Build, commit the generated file, and run the tests: they pass.
- [x] Run T7-06 to T7-09; update `verify.sh`; run `scripts/verify.sh`: exit 0.
- [x] Commit: `USC: T7 OpenAPI document`.

## How to test

```bash
dotnet build -c Release && git diff --stat docs/api/openapi.json     # no diff
docker compose up -d --build && curl -s http://localhost:8080/openapi/v1.json | jq '.paths | keys'
dotnet test tests/Keyloop.Scheduler.Api.Tests -- --filter-class "*OpenApi*"
```

Expected: `["/appointments","/appointments/{id}"]`; OpenAPI tests pass; `git diff` is empty.

## Definition of done

- [x] AC 1–5 hold; T7-01 to T7-09 pass.
- [x] `project-code-review` in a fresh subagent (diff + ADR 0008 + api-contract §4, §8) → no blocking findings.
- [x] AGENTS.md §8 report, including the resolved `Microsoft.OpenApi` version (ADR 0008 "not verified").

## Implementation record

`scripts/verify.sh` on 2026-11-30: 530 tests (T6's 524 plus 6), none failed or skipped; pins OK;
`openapi.json is current`.

### Test cases → evidence

| ID | Where | Result (2026-11-30) |
|---|---|---|
| T7-01 to T7-04 | `OpenApiDocumentTests` (5 tests) | RED first: the file was missing. Then pass |
| T7-05 | `OpenApiDocumentTests.Served__RunningApp__EqualsTheCommittedDocument` | RED first (`404`). Pass after the `servers` fix below |
| T7-06 | Script | Before the skip: the build failed with `OptionsValidationException: Persistence:LockTimeoutMs is required`. After: `env -u Persistence__ConnectionString dotnet build` passes. Also built in `mcr.microsoft.com/dotnet/sdk:10.0` (10.0.404) with `--network none`: `Build succeeded`, and the file is byte-identical to the macOS one |
| T7-07 | Script | Adding `503` to the GET: `git diff --exit-code` → exit 1 (10 lines added). Reverted → exit 0 |
| T7-08 | `dotnet list package --include-transitive` | `Microsoft.AspNetCore.OpenApi` 10.0.15, `Microsoft.Extensions.ApiDescription.Server` 10.0.15, `Microsoft.OpenApi` **2.13.0**; no `Microsoft.*` 11.x |
| T7-09 | `ErrorResponseTests`, `ProblemPipelineTests` | Pass: `text/plain`, `application/xml` and an empty type are still `415 UNSUPPORTED_MEDIA_TYPE` in contract shape |

Under Compose (Production, real PostgreSQL, port 18080, temporary project): `GET /openapi/v1.json`
→ `200`, paths `["/appointments","/appointments/{id}"]`, equal to the committed file after key
sorting; `text/plain` POST → `415 application/problem+json`.

### Where the implementation differs from this ticket

- **No stand-in ports.** The generation branch skips `AddDatabase` and sets `ValidateOnBuild = false`.
  The ports are never resolved while the document is written, and endpoint inference only checks
  that `BookingService` is registered. Without this, `ASPNETCORE_ENVIRONMENT=Development dotnet build`
  failed (T6 review nit 4). Builds in both environments now pass and give the same file.
- **No `servers` in the document.** The framework added `servers: [{"url": "http://localhost/"}]`
  from the request, so T7-05 failed. A document transformer clears it: paths are relative to
  where the document is served, which is the contract's base path `/` (§1).
- **Schema fidelity.** The first document said `status` was `integer | string` (web JSON defaults)
  and that `field` was required. `KeyloopProblem.Status` now uses strict number handling, and
  `FieldError.Field` defaults to `null`. T7-04 asserts both.
- **Test category.** T7-01 to T7-05 are `Category=Unit`: they read a file, or start the app with a
  fake reference-data reader and a host that is never contacted, as `CompositionTests` do. They
  also run under `VERIFY_SKIP_INTEGRATION=1`.
- **T7-06 without stopping Docker.** Other stacks on the machine use Docker, and port 5432 is
  taken by an unrelated database. Instead the build ran in a container with no network.
- **The `Idempotency-Key` schema is `string`, not `format: uuid`**, because the quoted Structured
  Field form (contract §2.1) isn't a bare UUID.

### Independent review (fresh subagent, 2026-11-30)

Approved, with no blocking or should-fix findings. The reviewer re-ran `verify.sh` (530 passed),
the T7-07 mutation, a Development build and a container `--target build`. Nits:
1. The `verify.sh` step 6 comment overstated it: an up-to-date build doesn't regenerate the
   document. **Fixed:** the comment now says so, and that T7-05 catches a hand-edited file.
2. The document leaves out facts that JSON Schema could carry but contract §8 doesn't require:
   `Location` on `201`, `Retry-After` on `503`, `additionalProperties: false` on the request,
   `format` on response IDs and times, the `status` enum. **Open:** a possible follow-up,
   for the human to decide.
3. The tag (`AppointmentEndpoints`) and title (`Keyloop.Scheduler.Api | v1`) come from code
   names. **Open:** cosmetic, a possible follow-up.

### Outside T7: a flaky lock-wait test fixed in this PR

The first CI run of PR #11 failed `Execute__StoredKeyFoundAfterALockWait__AnswersWithTheMeasuredWait(2)`.
It measured 299.94 ms against a 300 ms lower bound. The flaw predates T7: the product measures
lock wait with `Stopwatch`, while six Persistence tests used `Task.Delay(Hold)` as their lower bound,
and `Task.Delay` can finish early. A probe measuring `Task.Delay(300 ms)` with `Stopwatch` found
early finishes on macOS (2 of 200, shortest 299.49 ms) and in a Linux container (6 of 200,
shortest 278.95 ms). `HeldTransaction.HoldAsync` now returns the hold as `Stopwatch` measured it,
and the tests use that as their bound. Test-only change: after it, CI passed.
