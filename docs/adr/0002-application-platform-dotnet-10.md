# 0002. Application platform: C# on .NET 10 (LTS) with ASP.NET Core

- **Status:** Accepted (2026-11-28)
- **Date:** 2026-11-28
- **Deciders:** Human (project owner; stated a preference for C#/.NET 10 on 2026-11-28);
  proposed by AI
- **Related:** NFR-4, NFR-6, NFR-7, NFR-8; ADR 0001; [`docs/tooling.md`](../tooling.md)

## Context

The application needs an HTTP API, a transactional datastore client, structured logging,
input validation and an automated test framework. The .NET 10 SDK (10.0.201) is already installed,
and the Microsoft Learn MCP is set up to verify .NET APIs (AGENTS.md §7.3).

Facts checked against official documentation on 2026-11-28:
- .NET 10 is a Long Term Support release, released November 2025 and supported until
  November 2028. .NET 11 is a Standard Term Support release, also supported until November 2028.
  Source: <https://learn.microsoft.com/dotnet/core/releases-and-support>.
- ASP.NET Core and Entity Framework Core follow the lifecycle of their .NET release. Source:
  <https://learn.microsoft.com/lifecycle/faq/dotnet-core>.
- ASP.NET Core supports Problem Details for HTTP APIs (RFC 9457) and built-in validation for
  minimal APIs in .NET 10. Sources:
  <https://learn.microsoft.com/aspnet/core/fundamentals/error-handling-api>,
  <https://learn.microsoft.com/aspnet/core/release-notes/aspnetcore-10.0>.

## Options considered

### Option A — C# on .NET 10 (LTS), ASP.NET Core
- Pros: the human's stated preference; already installed; built-in HTTP, dependency injection,
  configuration, logging, Problem Details and validation; mature PostgreSQL and SQL Server
  drivers; strong typing; docs verifiable through Microsoft Learn MCP.
- Cons: .NET 10 support ends November 2028, so an upgrade to the next LTS will be needed for a
  longer-lived product.

### Option B — C# on .NET 11 (STS)
- Pros: newest features.
- Cons: released November 2026, so fewer third-party libraries have caught up; same end of
  support as .NET 10 (November 2028) with less maturity. No feature we need is 11-only.

### Option C — Java 21 with Spring Boot
- Pros: mature and widely used for enterprise back ends; strong transaction support.
- Cons: not the human's preference; not installed; no gain for this problem over Option A.

### Option D — TypeScript on Node.js
- Pros: lightweight HTTP APIs; fast iteration.
- Cons: not the human's preference; weaker typing at runtime and at the persistence boundary;
  no gain over Option A here.

## Comparison

| Criterion | A: .NET 10 | B: .NET 11 | C: Java/Spring | D: Node/TS |
|---|---|---|---|---|
| Human preference | Yes | Close | No | No |
| Support horizon | LTS, to Nov 2028 | STS, to Nov 2028 | (not assessed) | (not assessed) |
| Library maturity for our needs | High | Catching up | High | Medium-high |
| Already set up locally | Yes | No | No | Not checked |
| API verification tooling (AGENTS.md §7.3) | Microsoft Learn MCP | Microsoft Learn MCP | None set up | None set up |

## Decision

We choose **Option A: C# on .NET 10 with ASP.NET Core.** It matches the human's preference and is
the current LTS. It is installed, and its APIs can be verified against official docs. Option B
has no feature we need and is less mature for the same support end date. Options C and D bring
no advantage for this problem.

## Consequences

- Positive: built-in support covers validation, Problem Details, logging and configuration
  with no extra dependency for those concerns.
- Negative / accepted downsides: an upgrade to the next LTS before November 2028 if the product
  lives on.
- Cost and difficulty of reversing: high once code exists. The domain rules are plain C#, but a
  platform change is a rewrite.
- Follow-ups (each needs its own approval):
  - Phase 3: data-access library ADR (e.g. EF Core with the Npgsql provider vs a micro-ORM vs raw
    driver), and test strategy and tooling ADR.
  - After acceptance: add the planned `dotnet-development` skill (AGENTS.md §10); update
    `docs/tooling.md` (.NET SDK status → approved); start using Microsoft Learn MCP for API checks.
  - Minimal APIs vs controllers, formatter and analyzer settings: conventions in the
    `dotnet-development` skill.

## Verification

- `dotnet --version` reports a 10.0 SDK in the dev environment and CI.
- The build runs with warnings as errors and the chosen analyzers (AGENTS.md §6), set up in
  Phase 4.
