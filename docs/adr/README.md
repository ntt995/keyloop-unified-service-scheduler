# Architecture Decision Records

An ADR records one significant decision: its context, the options considered, the choice made,
and its consequences. `AGENTS.md` §4 defines which decisions need one.

## Conventions

- **File name:** `NNNN-kebab-case-title.md`, numbered sequentially from `0001`.
- **Template:** [`0000-template.md`](0000-template.md).
- **Status lifecycle:** `Proposed` → `Accepted` → (`Superseded by NNNN` | `Deprecated`).
  `Rejected` is also a valid end state. Keep rejected ADRs, because they record what was considered.
- **Approval:** only a human moves an ADR to `Accepted`. Log the approval in `docs/ai-collaboration.md`.
- **Immutability:** an accepted ADR is not rewritten. To change a decision, write a new ADR that
  supersedes it, and update the old ADR's status line only.
- **Scope:** one decision per ADR. Link to design docs for detail. Don't copy them.

## Index

| # | Title | Status | Date |
|---|-------|--------|------|
| [0001](0001-single-deployable-modular-monolith.md) | One deployable application (modular monolith) plus one datastore | Accepted | 2026-11-28 |
| [0002](0002-application-platform-dotnet-10.md) | Application platform: C# on .NET 10 (LTS) with ASP.NET Core | Accepted | 2026-11-28 |
| [0003](0003-http-json-api-with-idempotency-keys.md) | HTTP/JSON resource API with idempotency keys and Problem Details errors | Accepted | 2026-11-28 |
| [0004](0004-datastore-postgresql.md) | Datastore: PostgreSQL 18 | Accepted | 2026-11-28 |
| [0005](0005-concurrency-per-dealership-lock-plus-exclusion-constraints.md) | Concurrency control: per-dealership lock plus exclusion constraints | Accepted | 2026-11-28 |
| [0006](0006-container-based-local-runtime.md) | Runtime and local environment: container images and Docker Compose | Accepted | 2026-11-28 |
| [0007](0007-data-access-dapper-dbup-migration-job.md) | Data access with Dapper over Npgsql; schema migrations with DbUp in a one-shot Compose job | Accepted | 2026-11-28 |
| [0008](0008-openapi-document-generation.md) | Publish the API contract as an OpenAPI document generated from the code | Accepted | 2026-11-29 |
| [0009](0009-test-strategy.md) | Test strategy: xUnit v3 on Microsoft Testing Platform, WebApplicationFactory, Testcontainers PostgreSQL | Accepted | 2026-11-29 |
| [0010](0010-postman-newman-smoke-tests.md) | API smoke tests against the Compose stack: a Postman collection, run with Newman | Accepted; decision 6 superseded by 0012 | 2026-11-30 |
| [0011](0011-insert-deadlock-is-a-vehicle-conflict.md) | A deadlock on the appointment insert is handled as a vehicle conflict | Accepted | 2026-11-30 |
| [0012](0012-smoke-test-dates-within-booking-horizon.md) | Smoke-test dates within the booking horizon, on a fresh database each run | Accepted | 2026-12-03 |
