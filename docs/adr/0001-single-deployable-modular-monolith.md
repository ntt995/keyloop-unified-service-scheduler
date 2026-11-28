# 0001. One deployable application (modular monolith) plus one datastore

- **Status:** Accepted (2026-11-28)
- **Date:** 2026-11-28
- **Related:** NFR-1, NFR-4, NFR-5, NFR-8; [`capacity.md`](../design/capacity.md) §3, §5;
  [`architecture.md`](../design/architecture.md) §2

## Context

The system has two operations (book, fetch), one writer path, and one central invariant: no
overlapping bookings of a bay, technician or vehicle (NFR-1). The capacity estimate found
modest demand (~10 booking attempts/s and ~21 reads/s at peak) and that contention is
per dealership. Nothing in the demand figures requires more than one application instance and
one datastore. That this is *enough* is a hypothesis to confirm by load test (capacity §3).

The atomic check-and-insert (FR-3) is simplest when the check and the write happen in one
transaction against one datastore.

## Options considered

### Option A — One deployable, organised as modules (modular monolith)
One process with internal modules (HTTP endpoints, booking service, scheduling rules,
persistence), one datastore.
- Pros: the check and the insert share one local transaction; one thing to build, run, test and
  debug; the module boundaries keep the rules testable and allow a later split.
- Cons: modules scale and deploy together; boundaries are kept by discipline, not by the network.

### Option B — Separate services (e.g. booking, availability, reference data)
- Pros: independent deployment and scaling per service.
- Cons: the availability check and the insert cross a service boundary, so atomicity needs a
  distributed protocol (saga, reservation with expiry, or distributed lock). More moving parts,
  network failure modes, and test setup. No requirement needs independent scaling.

### Option C — Serverless functions per operation
- Pros: no server to manage; scales to zero.
- Cons: needs a cloud target, which is out of scope; cold starts work against NFR-4; local
  one-command run (NFR-8) is harder; the concurrency control still lives in the datastore.

## Comparison

| Criterion | A: Modular monolith | B: Services | C: Serverless |
|---|---|---|---|
| NFR-1 atomic check and insert | One local transaction | Distributed protocol needed | Datastore transaction; OK |
| NFR-4 latency | In-process calls | Extra network hops | Cold starts |
| NFR-5 could scale out | Yes, stateless instances | Yes | Yes |
| NFR-8 one-command local run | Simple | Several containers and wiring | Needs emulators |
| Complexity / assessment fit | Lowest | High | Medium, needs cloud |
| Reversibility | Can split modules later | Hard to merge back | Medium |

## Decision

We choose **Option A**: one stateless deployable with internal modules, and one datastore.
Option B pays for independent scaling that no requirement needs, and makes the central
invariant harder to guarantee. Option C needs a hosting target that is out of scope.

## Consequences

- Positive: the booking is one local transaction; the whole system runs as two containers
  (ADR 0006); tests can exercise it end to end.
- Negative / accepted downsides: all modules release together. Module boundaries need code review
  to stay clean.
- Cost and difficulty of reversing: moderate. Because the scheduling rules are pure and
  persistence is behind one module, a later split (e.g. a read-only availability service for
  "browse availability", capacity §4) is possible without rewriting the rules.
- Follow-ups: project and namespace layout in detailed design (Phase 3).

## Verification

- Design review: every component in `architecture.md` §2.2 lives in the one deployable.
- Phase 4: the end-to-end tests (including AC-7) run against one API instance and one
  datastore. The load test confirms or refutes the "one datastore is enough" hypothesis.
