# 0003. HTTP/JSON resource API with idempotency keys and Problem Details errors

- **Status:** Accepted (2026-11-28)
- **Date:** 2026-11-28
- **Related:** FR-1 to FR-5, NFR-3, NFR-6, NFR-7; ADR 0002;
  [`architecture.md`](../design/architecture.md) §4, Q-1

## Context

Delivery is API only (human decision, Phase 1). There are two operations: create an appointment
and fetch one by ID. Clients are unknown: a customer self-service app and a staff tool, both out
of scope. A booking can be retried after a timeout, and a retry must not create a duplicate
(NFR-3). Rejections must list every failed reason in a machine-readable way (FR-4), without
leaking internals (NFR-6).

## Options considered

### Option A — HTTP/JSON resource API
`POST /appointments` with an `Idempotency-Key` header; `GET /appointments/{id}`. Errors as
Problem Details (RFC 9457) with a stable `code` per reason, and a list of reasons for FR-4.
- Pros: any client can call it (browser, mobile, curl, test tools); built-in support in ASP.NET
  Core (ADR 0002), including Problem Details; easy to describe with OpenAPI; easy to test.
- Cons: no compile-time contract for clients unless an OpenAPI document is published; the
  idempotency-key header is a convention clients must follow, not part of core HTTP semantics.

### Option B — gRPC
- Pros: strict schema and generated clients; efficient binary encoding.
- Cons: browsers need a proxy (gRPC-Web); harder to call by hand; the efficiency gain doesn't
  matter at ~31 requests/s; the error model is less suited to listing several business reasons.

### Option C — GraphQL
- Pros: flexible reads for varied clients.
- Cons: built for many entity shapes and flexible queries; we have one write and one read.
  Idempotency and error codes need custom conventions. More library surface for no gain.

## Comparison

| Criterion | A: HTTP/JSON | B: gRPC | C: GraphQL |
|---|---|---|---|
| Fits unknown and browser clients | Yes | Needs proxy | Yes |
| NFR-3 idempotent create | Header convention, simple | Custom metadata | Custom |
| FR-4 / NFR-6 structured errors | Problem Details, built in | Status + details, custom | Custom error extensions |
| Extra dependencies | None beyond ASP.NET Core | gRPC tooling | GraphQL server library |
| Testability by hand and in tests | High | Medium | Medium |

## Decision

We choose **Option A**: an HTTP/JSON resource API. Create takes a **required**
`Idempotency-Key` header, and errors use Problem Details with a stable code per reason. It is
the simplest option that serves unknown clients, and it needs no extra dependency. gRPC and
GraphQL solve problems we don't have.

## Consequences

- Positive: callable and testable with standard tools; error format consistent across
  validation, business-rule and unavailability errors.
- Negative / accepted downsides: clients rely on the published contract (OpenAPI document, if
  approved in Phase 3) rather than generated stubs.
- Cost and difficulty of reversing: low to medium. The booking service doesn't depend on the
  transport, so another transport could be added beside it.
- Follow-ups (Phase 3 API contract): exact status codes per outcome, error codes, payload
  shapes, time format (RFC 3339 with offset, A-9), whether to publish an OpenAPI document (a
  possible new dependency, needs approval), and how the request fingerprint is computed.
  Q-1 is resolved (Option A): a retry of a rejected request is evaluated again (NFR-3).

## Verification

- API-level tests for AC-1 to AC-12 assert status codes, error codes and Problem Details bodies.
- AC-8 test: same key and payload → original appointment; same key and different payload →
  key-reuse error.
- Retry after the start time: book for 14:00 at 13:59 (injectable clock), drop the response,
  retry at 14:01 → original appointment, not "start in the past". The order is defined in
  [`architecture.md`](../design/architecture.md) §3.1.
- Same key sent in parallel with payloads for two different dealerships → one confirmed, the
  other gets the key-reuse error (not a server error).
- Review check: no stack traces or internal identifiers in error bodies (NFR-6).
