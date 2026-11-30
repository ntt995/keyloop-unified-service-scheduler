# Tooling and MCP Servers

What's available, what's in use, and the policy for adding more. `AGENTS.md` §3 and §9 set the
approval and secrets rules. This file holds the assessment.

## Policy

1. **Add only when needed.** A tool or MCP server is introduced when a concrete task needs it,
   not in anticipation.
2. **Approval and record.** Before adding one, record its purpose, access requirements, security
   implications, and expected benefit below, and get human approval. Log the decision in
   `docs/ai-collaboration.md`.
3. **No secrets in the repo.** A project-scoped `.mcp.json` (if one is ever added) may reference
   environment variables (`${VAR}`) only, never literal tokens or passwords.
4. **Least privilege.** Prefer read-only access, local or dev-only targets, and narrowly scoped
   tokens.
5. **AI output from tools is still unverified.** Docs lookups and generated snippets still go
   through the verification rules in `AGENTS.md` §7.

## Local development tools (observed 2026-11-28)

| Tool | Version | Status | Notes |
|------|---------|--------|-------|
| git | 2.45.2 | In use | Repo initialised in Phase 0 |
| .NET SDK | 10.0.201 | **Approved** (ADR [0002](adr/0002-application-platform-dotnet-10.md), 2026-11-28) | Target .NET 10 LTS |
| Docker | 29.9.3 | **Approved** (ADR [0006](adr/0006-container-based-local-runtime.md), 2026-11-28) | Docker Compose for the one-command local run. How integration tests use it is decided in the Phase 3 test-strategy ADR |
| PostgreSQL | 18 (official container image) | **Approved** (ADR [0004](adr/0004-datastore-postgresql.md), 2026-11-28) | Runs as a container; no local install |
| GitHub CLI (`gh`) | — | Not installed | Only needed if a GitHub remote is used |
| Postman app | — | **Approved** (ADR [0010](adr/0010-postman-newman-smoke-tests.md), 2026-11-30) | Optional. Imports the files in `tests/api/postman/` from disk. Needs no account or cloud sync for this. Use only the repo's synthetic data |
| Newman (through `npx`) | 6.2.3 | **Approved** (ADR 0010, 2026-11-30) | Runs this repo's collection against a local stack, from `scripts/api-smoke.sh` only. Needs Node and, on first use, the npm registry. On 2026-11-30 `npm audit` reported 19 vulnerabilities (1 critical) in its 148-package tree; only the top version is pinned. Run no third-party collections and use no real credentials |

## Approved libraries

Exact pins. Upgrades go through review ([ADR 0007](adr/0007-data-access-dapper-dbup-migration-job.md) rule 7).

| Package | Version | Used by | Status | Notes |
|---------|---------|---------|--------|-------|
| Npgsql | 10.0.4 | API, migrator | **Approved** (ADR 0007, 2026-11-28) | PostgreSQL driver. 10.0.4, not 11.0.0, because 11.0.0 pulls `Microsoft.Extensions.*` 11.0.0 into a .NET 10 app |
| Dapper | 2.1.100 | API | **Approved** (ADR 0007, 2026-11-28) | Hand-written SQL; booking transaction follows ADR 0007 rules 1–5 |
| dbup-postgresql (brings dbup-core) | 7.0.1 | Migrator only | **Approved** (ADR 0007, 2026-11-28) | Versioned SQL migrations, journal table, one transaction per script. Never referenced by the API |
| xunit.v3 (brings xunit.v3.mtp-v2) | 4.0.3 | Test projects only | **Approved** (ADR [0009](adr/0009-test-strategy.md), 2026-11-29) | Runs on Microsoft Testing Platform (`global.json` test runner). `Microsoft.NET.Test.Sdk` and `xunit.runner.visualstudio` are not referenced |
| Microsoft.AspNetCore.Mvc.Testing | 10.0.15 | Api.Tests only | **Approved** (ADR 0009, 2026-11-29) | WebApplicationFactory. 10.0.15, not 11.0.0, because 11.0.0 targets .NET 11 and needs `Microsoft.Extensions.*` 11.x |
| Testcontainers.PostgreSql (brings Testcontainers) | 4.17.0 | TestSupport only | **Approved** (ADR 0009, 2026-11-29) | Throwaway `postgres:18` per test assembly with the real init script and migrations. Its transitive packages (Docker.DotNet.Enhanced, SSH.NET, SharpZipLib) stay in test projects |
| Microsoft.AspNetCore.OpenApi | 10.0.15 | Api | **Approved** (ADR [0008](adr/0008-openapi-document-generation.md), 2026-11-29) | Generates the OpenAPI 3.1 `v1` document, served at `/openapi/v1.json`. `Microsoft.OpenApi` stays transitive (2.x). Not 11.0.0, which targets .NET 11 |
| Microsoft.Extensions.ApiDescription.Server | 10.0.15 | Api (build-time only) | **Approved** (ADR 0008, 2026-11-29) | Writes `docs/api/openapi.json` during `dotnet build`. No runtime assets |

## MCP servers: assessment

| MCP server | Purpose | Access requirements | Security implications | Expected benefit | Status |
|------------|---------|---------------------|-----------------------|------------------|--------|
| **Microsoft Learn** (`microsoft-docs` plugin, user-level) | Search and fetch official Microsoft/.NET docs and code samples | None; public, unauthenticated | Read-only. Sends search queries to Microsoft. Don't put project secrets or personal data in queries | Verifies .NET APIs and signatures against official docs, which reduces hallucinated APIs | Installed. **In use** since ADR 0002 was accepted (2026-11-28) |
| **GitHub** (`gh` CLI or GitHub MCP) | PRs, issues, CI status | Personal access token scoped to this repo, stored in the OS keychain or an env var | The token can write to the repo. Use fine-grained scope and never commit it | PR-based review flow and CI visibility | **Deferred**. Only if a remote is used |
| **Database MCP** (engine-specific) | Inspect schema and run read-only queries during development | Connection to a **local dev** database; read-only credentials via env var | Risk of data changes or leaks if pointed at a non-dev database. Read-only user, local only | Verifies migrations and query behaviour directly | **Deferred**. Engine is now PostgreSQL (ADR 0004). Add only if needed, with approval |

## Change log

| Date | Change | Approved by |
|------|--------|-------------|
| 2026-11-28 | Initial assessment. No project-scoped MCP servers added | Pending Phase 0 review |
| 2026-11-28 | .NET SDK, Docker and PostgreSQL 18 approved through ADRs 0002, 0004, 0006; Microsoft Learn MCP now in use | Human (ADR acceptance) |
| 2026-11-28 | Npgsql 10.0.4, Dapper 2.1.100 and dbup-postgresql 7.0.1 approved through ADR 0007 | Human (ADR acceptance) |
| 2026-11-29 | xunit.v3 4.0.3, Microsoft.AspNetCore.Mvc.Testing 10.0.15 and Testcontainers.PostgreSql 4.17.0 approved through ADR 0009 | Human (ADR acceptance) |
| 2026-11-29 | Microsoft.AspNetCore.OpenApi 10.0.15 and Microsoft.Extensions.ApiDescription.Server 10.0.15 approved through ADR 0008 | Human (ADR acceptance) |
| 2026-11-30 | Postman app and Newman 6.2.3 approved through ADR 0010, for API smoke tests against the Compose stack | Human (ADR acceptance) |
