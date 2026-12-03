# High-Level Design — The Unified Service Scheduler

- **Status:** Approved (2026-11-28); amended 2026-11-28: §3.2 insert rows cover a request that breaks both the key and vehicle constraints (human-approved; ADR 0007 rule 4); ADR 0007 added to the decision table and §8 deployment view (migrator job) after its acceptance; amended 2026-11-29: Q-2 marked resolved (data-model §10.4); amended 2026-12-02: §3.2 gains the insert-deadlock row (human-approved; ADR 0011); amended 2026-12-02: assumption statuses settled by the human after T9 verification; amended 2026-12-03: §3.2 business rules include the 6-month horizon (human-approved; requirements A-12)
- **Date:** 2026-11-28
- **Depends on:** [`requirements.md`](requirements.md) (approved), [`capacity.md`](capacity.md) (approved)
- **Decisions:** each significant choice is an ADR (all `Accepted` 2026-11-28). This document links to them
  and does not repeat their reasoning.

| ADR | Decision |
|---|---|
| [0001](../adr/0001-single-deployable-modular-monolith.md) | One deployable application plus one datastore |
| [0002](../adr/0002-application-platform-dotnet-10.md) | C# on .NET 10 (LTS) with ASP.NET Core |
| [0003](../adr/0003-http-json-api-with-idempotency-keys.md) | HTTP/JSON resource API, idempotency keys, Problem Details errors |
| [0004](../adr/0004-datastore-postgresql.md) | PostgreSQL 18 |
| [0005](../adr/0005-concurrency-per-dealership-lock-plus-exclusion-constraints.md) | Per-dealership lock in the booking transaction, with database exclusion constraints as a backstop |
| [0006](../adr/0006-container-based-local-runtime.md) | Container images and Docker Compose for the one-command local run |
| [0007](../adr/0007-data-access-dapper-dbup-migration-job.md) | Data access with Dapper over Npgsql; schema migrations with DbUp in a one-shot Compose job |

---

## 1. Context

```mermaid
flowchart LR
  customer["Customer<br/>(self-service client)"]
  staff["Dealership staff<br/>(advisor client)"]
  api["Unified Service Scheduler<br/>(HTTP/JSON API)"]
  db[("Scheduler datastore")]
  customer -- "book / fetch appointment" --> api
  staff -- "book / fetch appointment" --> api
  api -- "read reference data,<br/>write appointments" --> db
```

- Both actors call the same operations (A-11). Their client applications are out of scope (API
  only).
- There are **no external systems**: no notification, payment, identity or dealer-management
  integration (requirements §8). Reference data is seeded (A-10).

## 2. Containers and components

### 2.1 Containers

| Container | Responsibility | State | Decided in |
|---|---|---|---|
| **Scheduler API** | Validates requests, runs the availability check and allocation, persists appointments, serves reads | Stateless between requests (NFR-5) | ADR 0001, 0002 |
| **Scheduler datastore** | Durable store for reference data, appointments and idempotency records. Enforces the no-overlap invariants as a backstop | All persistent state | ADR 0004, 0005 |

The API is the **only** writer and reader of the datastore. It owns the whole schema.

### 2.2 Components inside the Scheduler API

```mermaid
flowchart TB
  subgraph api["Scheduler API (one process)"]
    http["HTTP endpoints<br/>input validation, idempotency key,<br/>error mapping, correlation ID"]
    booking["Booking service<br/>orchestrates FR-1 to FR-4<br/>owns the transaction"]
    domain["Scheduling rules (pure)<br/>intervals, opening hours, time zones,<br/>qualification, deterministic pick (A-4)"]
    persist["Persistence<br/>queries, locks, inserts;<br/>maps constraint violations"]
  end
  db[("Datastore")]
  http --> booking
  booking --> domain
  booking --> persist
  persist --> db
```

| Component | Responsibility | Why it exists |
|---|---|---|
| HTTP endpoints | Parse and validate input at the boundary (NFR-6), require the idempotency key (NFR-3), map outcomes to responses without leaking internals, attach the correlation ID (NFR-7) | FR-1 validation, NFR-3, NFR-6, NFR-7 |
| Booking service | Runs one booking as one transaction: lock, check, pick, insert, commit (ADR 0005). Logs every outcome | FR-2, FR-3, FR-4, NFR-1, NFR-2 |
| Scheduling rules | Pure functions, no I/O: interval `[start, start + duration)`, opening hours in the dealership's time zone (A-8, A-9), qualification (I-3), choosing one bay and one technician (A-4). Takes the current time from an injectable clock | Correctness rules are unit-testable without a database (NFR-8) |
| Persistence | Reads reference data and overlapping appointments, takes the dealership lock, inserts, and turns constraint violations into domain outcomes | Keeps datastore specifics out of the rules |

These are **modules inside one deployable**, not services (ADR 0001). How they map to projects
and namespaces is decided in detailed design.

### 2.3 Data ownership (conceptual)

| Data | Written by | Lifetime |
|---|---|---|
| Dealerships, bays, technicians, qualifications, service types, customers, vehicles | Seed process only (A-10) | Static during the assessment |
| Appointments | Booking service | 3 years (C-12). The purge or archive method is future work (capacity R-6) |
| Idempotency key plus a fingerprint of the request payload, stored on the confirmed appointment (Q-1, Option A). Rejected requests store nothing | Booking service, in the same insert as the appointment | Same as the appointment (3 years) |

The table design is decided in Phase 3.

## 3. Key flows

### 3.1 Book an appointment: success

```mermaid
sequenceDiagram
  autonumber
  participant C as Client
  participant H as HTTP endpoints
  participant B as Booking service
  participant R as Scheduling rules
  participant D as Datastore
  C->>H: Create appointment (Idempotency-Key K, customer, vehicle, service type, dealership, start)
  H->>H: Validate shape and required fields (no time-dependent rules)
  H->>B: Book(request, K)
  B->>D: Replay lookup: stored result for K? (no lock)
  D-->>B: none
  B->>D: Begin transaction
  B->>D: Load reference data (service type, dealership, vehicle-customer link)
  B->>R: Validate business rules, including time-sensitive ones (start not in past, within opening hours)
  R-->>B: ok, interval [start, end)
  B->>D: Lock dealership (waits if another booking holds it)
  B->>D: Under-lock key check: stored result for K?
  D-->>B: none
  B->>D: Load bays, qualified technicians, and appointments overlapping [start, end)
  B->>R: Pick a free bay and a free qualified technician (A-4), and check the vehicle is free
  R-->>B: bay B, technician T
  B->>D: Insert appointment with K and the request fingerprint
  B->>D: Commit (releases the lock)
  B-->>H: Confirmed appointment
  H-->>C: Created, appointment with ID, bay, technician, start, end
```

**Booking order.** This is the single definition of the order. The ADRs link here rather than
repeating it.

1. **Validate the request shape** (steps 2–3): required fields, formats. Nothing that depends on
   the current time or on stored data.
2. **Replay a matching stored result** (steps 4–5): if a result for K exists with the same request
   fingerprint, return it unchanged and stop. If it exists with a different fingerprint, return
   the key-reuse error and stop. No lock is needed: this only returns results that are already
   committed. It comes **before** the time-sensitive rules. Otherwise a booking for 14:00 that
   committed at 13:59 and lost its response would fail "start in the past" when retried at 14:01
   (NFR-3).
3. **New bookings only: reference data and business rules** (steps 6–9), including the
   time-sensitive ones (start in the past, opening hours). They run before the lock, so the lock
   is held as briefly as possible.
4. **Take the dealership lock** in its own statement (step 10).
5. **Under-lock key check** (steps 11–12), with the same handling as step 2. It catches
   simultaneous copies of the same request, which share a dealership and therefore queue on the
   same lock.
6. **Check availability, pick, insert, commit** (steps 13–17). The appointment is stored with K
   and the request fingerprint.
7. **Unique-key violation on insert:** another request with the same K but a *different*
   dealership committed first. It held a different lock, so step 5 couldn't see it. This is
   reported as the **key-reuse error**. Identical copies always share a dealership, so they are
   always caught at step 5, never here.

The confirmed response is sent only after the commit returns (NFR-2). The transaction uses Read
Committed, and steps 11 and 13 are separate statements after the lock, so they see everything
committed before the lock was granted, including the previous holder's appointment. Steps 4–6 are
required by the lock protocol in
[ADR 0005](../adr/0005-concurrency-per-dealership-lock-plus-exclusion-constraints.md), not a
preference.

### 3.2 Failure paths of the booking flow

| Step | Failure | Outcome for the caller | Persisted |
|---|---|---|---|
| Validate shape | Missing or malformed field | Validation error listing the fields | Nothing |
| Replay lookup or under-lock key check | K already used with a different request payload | Key-reuse error | Nothing |
| Load reference data | Unknown customer, vehicle, service type or dealership; vehicle not owned by customer | Specific validation error (FR-1, AC-10) | Nothing |
| Business rules (new bookings only; replays never reach this step) | Start in the past or more than 6 months ahead; interval outside opening hours | Specific validation error (AC-10, AC-11, AC-14) | Nothing |
| Pick | No free bay, no free qualified technician, or the vehicle already booked | Rejection listing **every** failed constraint (FR-4) | Nothing |
| Insert | Exclusion constraint violated on the vehicle, and K is **not** stored: another booking for the same vehicle at a *different* dealership committed first (ADR 0005) | Rejection `VEHICLE_ALREADY_BOOKED` | Nothing (transaction rolled back) |
| Insert | Unique-key violation on K, or a vehicle exclusion violation, where K is **already stored** by another request: the same key was used at a different dealership, which committed first. One insert can break both constraints, and PostgreSQL reports only one, so the outcome is decided by looking up K again after rollback ([ADR 0007](../adr/0007-data-access-dapper-dbup-migration-job.md) rule 4) | Key-reuse error (key outcomes take precedence, following the booking order) | Nothing (transaction rolled back) |
| Insert | Deadlock (`40P01`) raised by the insert: two bookings of one vehicle at different dealerships each found the other's uncommitted row ([ADR 0011](../adr/0011-insert-deadlock-is-a-vehicle-conflict.md)). The same lookup of K follows as for the vehicle exclusion violation: key outcomes first, otherwise `VEHICLE_ALREADY_BOOKED`. The other booking usually hasn't committed yet, so this answer is inferred, and each one is logged as a warning | Key-reuse error, replay, or rejection `VEHICLE_ALREADY_BOOKED` | Nothing (transaction rolled back) |
| Insert | Exclusion constraint violated on a bay or technician: the lock protocol was broken (a bug, ADR 0005) | Generic server error with the correlation ID; logged as an error | Nothing (transaction rolled back) |
| Lock | Lock not granted within the lock timeout (heavy burst) | "Busy, retry later" response | Nothing |
| Any | Datastore unavailable or unexpected error | Generic server error with the correlation ID, no internals | Nothing |

### 3.3 Burst of requests for the same slot (AC-7)

```mermaid
sequenceDiagram
  participant R1 as Request 1
  participant R2 as Request 2..50
  participant D as Datastore
  R1->>D: Lock dealership D1 (granted)
  R2->>D: Lock dealership D1 (wait)
  R1->>D: Check, pick last bay and technician, insert, commit
  D-->>R2: Lock granted, one at a time
  R2->>D: Check: no bay or technician left
  R2-->>R2: Rejected NO_BAY_AVAILABLE / NO_QUALIFIED_TECHNICIAN_AVAILABLE (no retry)
```

Requests take turns per dealership, so there are no retry loops. The k-th waits about k × the
time per turn (capacity §2.3, C-18). Bookings at other dealerships are not affected.

### 3.4 Retried request with the same idempotency key (AC-8)

```mermaid
sequenceDiagram
  participant C as Client
  participant B as Booking service
  participant D as Datastore
  C->>B: Create appointment, key K (retry after a timeout, possibly after the start time)
  B->>D: Replay lookup: stored result for K? (before any time-sensitive rule)
  D-->>B: appointment A (same request fingerprint)
  B-->>C: Original appointment A (no new record)
  Note over B,D: Same K with a different fingerprint is rejected as a key-reuse error
```

| Case | Caught by | Result |
|---|---|---|
| Retry after the first attempt committed, even after the start time passed | Replay lookup (booking order item 2) | Original appointment |
| Two identical copies arrive at the same moment | Under-lock key check (item 5): same dealership, same lock | First is confirmed; second gets the original appointment |
| Same K, different payload, same dealership | Replay lookup or under-lock check | Key-reuse error |
| Same K, different payload, different dealerships, at the same moment | Unique-key violation on insert (item 7): different locks | First is confirmed; second gets the key-reuse error |
| Retry of a request that was **rejected** | Nothing stored (Q-1, Option A) | Evaluated again as a new booking, so time-sensitive rules apply |

### 3.5 Fetch an appointment (FR-5)

Read by ID, without a lock. Returns the appointment with all its associations and times, or
"not found".

## 4. API sketch

The contract is defined in Phase 3. Style per ADR 0003.

| Operation | Input | Success | Errors |
|---|---|---|---|
| Create appointment | `Idempotency-Key` header (required); customer ID, vehicle ID, service type ID, dealership ID, desired start (with explicit UTC offset, A-9) | Created: appointment ID, all associations, assigned bay and technician, start, end (UTC), status `Confirmed` | Validation (fields); business-rule validation (FR-1); unavailable, with every failed reason (FR-4); idempotency key reused with a different payload; busy (lock timeout); server error |
| Get appointment | Appointment ID | The appointment as above | Not found; validation (malformed ID) |

Error bodies use one consistent, machine-readable format with a stable code per reason
(ADR 0003). The FR-4 codes in the requirements are illustrative until the Phase 3 contract.

## 5. Consistency and concurrency

**Guarantee (NFR-1):** under any interleaving of requests, I-1 (bay), I-2 (technician) and I-7
(vehicle) hold for confirmed appointments. A request is confirmed only if the check and the
insert see the same state.

**Mechanism:** [ADR 0005](../adr/0005-concurrency-per-dealership-lock-plus-exclusion-constraints.md).
In short: each booking runs in one transaction that first locks its dealership, so bookings for
the same dealership take turns. Database exclusion constraints on (bay, interval),
(technician, interval) and (vehicle, interval) reject any overlap that slips through. That
includes the one case the dealership lock doesn't cover: the same vehicle booked at two
different dealerships at the same moment.

**Other invariants:** I-3, I-4, I-5 and I-6 are checked by the scheduling rules before insert and
can't be broken by concurrency, because reference data doesn't change at runtime (A-10).

## 6. Failure modes

| Failure | Detection | What the user sees | Recovery |
|---|---|---|---|
| Two bookings race for the same resources | Dealership lock; exclusion constraint as backstop | One confirmed; the others rejected with the reason | None needed |
| Client times out and retries | Idempotency key | The original result; no duplicate | None needed |
| Lock wait too long during a burst | Lock timeout | "Busy, retry later" | Client retries with the same key |
| Datastore down or connection lost | Connection error | Server error with the correlation ID | Transaction rolled back; nothing half-written |
| Process crash mid-booking | Uncommitted transaction rolled back by the datastore | Client gets no response, then retries with the same key | The retry either finds the committed result or books again |
| Crash after commit, before the response | — | Client gets no response | The retry with the same key returns the committed appointment |
| Clock skew or DST edge | Rules use UTC plus the dealership time zone; injectable clock in tests | Correct accept or reject at boundaries | Covered by tests (R-4) |

## 7. Observability (NFR-7)

To debug a failed booking in production you need:

- **A correlation ID** on every request, returned to the client in error responses and present on
  every log line for that request.
- **One structured log event per booking outcome**, with: correlation ID, idempotency key,
  dealership, service type, requested interval, outcome (`Confirmed` / rejected / validation
  error / busy / error), every rejection reason, assigned bay and technician when confirmed, and
  time spent waiting for the dealership lock.
- **No personal data in logs**: IDs only, no names or contact details (AGENTS.md §6).

Lock-wait time in the outcome log is what the Phase 4 burst test (AC-7) uses to measure C-18.
Metrics, tracing and dashboards are not required (capacity §5) and are not added.

## 8. Deployment view

```mermaid
flowchart LR
  subgraph host["Developer machine or CI runner"]
    subgraph compose["Docker Compose (ADR 0006)"]
      mig["Migrator job<br/>(DbUp, runs once, exits)"]
      app["Scheduler API container<br/>(.NET 10)"]
      pg[("PostgreSQL 18 container<br/>+ volume")]
    end
  end
  client["HTTP client / tests"] --> app
  mig -- "schema owner role:<br/>apply migrations" --> pg
  app -- "read/write role<br/>(no DDL)" --> pg
  mig -. "completed successfully<br/>before API starts" .-> app
```

One instance of each (NFR-5). The migrator is a short-lived job that serves no requests and holds
no domain logic. The API starts only after it exits successfully
([ADR 0007](../adr/0007-data-access-dapper-dbup-migration-job.md) Part 2, which extends ADR 0001
and ADR 0006). The migrator and the API use separate database roles (least privilege). No cloud
hosting is in scope. Secrets such as the database passwords come from environment variables,
never the repo (AGENTS.md §9).

## 9. Open questions

| ID | Question | Recommendation | Impact |
|---|---|---|---|
| Q-1 | When a booking was **rejected**, should a retry with the same key replay the rejection, or re-evaluate? | **Resolved 2026-11-28 (human): Option A.** The key and request fingerprint are stored with the confirmed appointment only; a rejected request retried with the same key is evaluated again. No separate key store or cleanup job. NFR-3 reworded and AC-13 added in `requirements.md`; C-15 rejected in `capacity.md` | — |
| Q-2 | Deterministic pick rule (A-4) | **Resolved 2026-11-29 (human, with `data-model.md`):** lowest bay `code`, then lowest technician `code`, compared ordinally in C# ([`data-model.md` §10.4](data-model.md#104-deterministic-pick-resolves-architecture-q-2)). A smarter rule (e.g. balance technician load) is future work | — |

---

### Assumptions
- One deployable and one datastore are enough; datastore capacity is a hypothesis to confirm by load
  test (capacity §3) — status: open (human, 2026-12-02; [test-results
  §9](../verification/test-results.md#9-status-of-the-open-assumptions-t9-ac-8): no load test at the
  peak rates of capacity §2.2 was run; known limitation L-2)
- Client applications (customer app, staff tool) are out of scope; only the API is built —
  status: confirmed (requirements §8)
- No cloud hosting target; the assessment runs locally or in CI through containers (ADR 0006) —
  status: confirmed (human, 2026-12-02; [test-results
  §9](../verification/test-results.md#9-status-of-the-open-assumptions-t9-ac-8): T9-05 and the CI
  job)
- Reference data does not change at runtime, so only appointment writes need concurrency control
  (A-10) — status: confirmed

### Risks
- **R-2 Concurrency** (from requirements) — high impact. Mitigated by ADR 0005 (lock plus
  constraint) and AC-7 with 50 requests.
- **R-7 Burst latency** (from capacity) — medium. A dealership lock makes requests wait in turn.
  Lock-wait time is logged, and a lock timeout bounds the worst case.
- **R-8 Datastore lock-in** — medium. Exclusion constraints and range types are
  PostgreSQL-specific (ADR 0004/0005). Moving to another engine means re-implementing the
  backstop.

### Verification
- Traced every FR to a flow: FR-1 → §3.1 steps 2 and 7–9 and the §3.2 validation rows; FR-2 → §3.1
  steps 10 and 13–15; FR-3 → §3.1 steps 16–19; FR-4 → §3.2 "Pick" and "Insert" rows; FR-5 → §3.5.
- Traced every NFR: NFR-1 → §5, §3.3; NFR-2 → §3.1 note; NFR-3 → §3.1 booking order items 2, 5 and 7, §3.4 table, Q-1 (resolved); NFR-4 → §3.3 and
  capacity §2.3; NFR-5 → §2.1 (stateless), §8; NFR-6 → §2.2 HTTP endpoints, §3.2; NFR-7 → §7;
  NFR-8 → §2.2 scheduling rules (pure, injectable clock), ADR 0006.
- Checked every component against a requirement (§2.2 "Why it exists"); nothing without one.
- Checked against official docs before relying on them (2026-11-28): PostgreSQL exclusion
  constraints with a WHERE predicate, btree_gist, `tstzrange` and `&&`, SQLSTATE 23P01, row
  locks held to transaction end, transaction-level advisory locks, supported versions;
  Npgsql range mapping; .NET 10 LTS support until November 2028; ASP.NET Core Problem Details
  (RFC 9457); SQL Server `sp_getapplock`. Sources are cited in the ADRs.
- **Not verified:** Mermaid diagrams were not rendered; their syntax was checked by reading only.
  Nothing is built yet, so no runtime verification is possible in this phase.
