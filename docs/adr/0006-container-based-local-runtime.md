# 0006. Runtime and local environment: container images and Docker Compose

- **Status:** Accepted (2026-11-28)
- **Date:** 2026-11-28

- **Related:** NFR-5, NFR-8; ADR 0001, 0002, 0004; [`architecture.md`](../design/architecture.md) §8;
  [`docs/tooling.md`](../tooling.md)

## Context

NFR-8 requires a one-command local run and automated tests that include the concurrency test
against a real datastore. The system is one API process plus PostgreSQL (ADR 0001, 0004). No cloud
hosting target is in scope. Docker 29.9.3 is installed but not yet approved (`docs/tooling.md`).
Choosing a runtime model needs human approval (AGENTS.md §3).

## Options considered

### Option A — Container images plus Docker Compose
An image for the API and the official PostgreSQL 18 image, wired by a Compose file; one
`docker compose up` starts both.
- Pros: one command; the same images run on any machine and in CI; the datastore version is
  pinned; no local PostgreSQL install; secrets passed as environment variables.
- Cons: requires Docker on the machine; container start adds seconds to the first run.

### Option B — Native processes: `dotnet run` plus a locally installed PostgreSQL
- Pros: no container runtime; fastest edit-run loop.
- Cons: not one command; PostgreSQL version and settings differ per machine; harder to reproduce
  in CI.

### Option C — .NET Aspire app host
- Pros: .NET-native local orchestration.
- Cons: adds Aspire packages and an orchestration project (new dependencies) for a two-container
  system; still needs a container runtime for PostgreSQL. More than we need.

## Comparison

| Criterion | A: Compose | B: Native | C: Aspire |
|---|---|---|---|
| NFR-8 one-command run | Yes | No | Yes |
| Reproducible across machines and CI | High | Low | High |
| New dependencies | Docker only | Local PostgreSQL install | Aspire packages + Docker |
| Complexity | Low | Low, but manual | Medium |

## Decision

We choose **Option A**: container images and Docker Compose. It meets the one-command
requirement with the fewest new dependencies, and gives the same PostgreSQL version everywhere.
B fails NFR-8. C adds an orchestration framework that a two-container system doesn't need.

## Consequences

- Positive: reproducible local and CI environments; the deployment view (`architecture.md` §8)
  is exactly what runs.
- Negative / accepted downsides: Docker is required to run the full system.
- Cost and difficulty of reversing: low. Compose files are small; the app runs natively too.
- Follow-ups:
  - After acceptance: mark Docker as approved in `docs/tooling.md`.
  - Phase 3 test strategy ADR: how integration tests get a datastore (e.g. a Compose service vs
    a container-per-test-run library). Adding a library needs its own approval.
  - No secrets in the Compose file: a git-ignored `.env` file or environment variables, with a
    committed `.env.example` holding placeholders only.

## Verification

- From a clean clone: `docker compose up` starts the API and the datastore; the API answers a
  booking request (Phase 4 hand-off check).
- Review check: no literal passwords in committed Compose or config files.
