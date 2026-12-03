# Requirements — The Unified Service Scheduler

- **Status:** Approved (2026-11-28); amended 2026-11-28: NFR-3 reworded and AC-13 added (architecture Q-1, Option A);
  amended 2026-12-03: FR-1 booking horizon of 6 months, AC-14 and A-12 (human-approved)
- **Date:** 2026-11-28
- **Source:** [`docs/assessment-brief.md`](../assessment-brief.md), plus human decisions logged in
  [`docs/ai-collaboration.md`](../ai-collaboration.md) (Entry 2)

This document says *what* the system must do. It is technology-neutral. *How* it's built is
covered by later design docs and ADRs.

---

## 1. Brief decomposition

| Brief phrase | What it implies |
|---|---|
| "request a service appointment for a specific vehicle, service type, and dealership at a desired time" | The booking input is customer, vehicle, service type, dealership, and desired start time. The requester picks *when*, not *which bay or technician*. |
| "availability of both a ServiceBay and a qualified Technician" | Two independent resource types are needed at the same time. Technicians have qualifications tied to service types. |
| "for the entire service duration" | Each service type has a duration. Availability is an interval check, not a point-in-time check. |
| "Before confirming" | Checking and confirming form one logical step. A confirmed appointment must still be valid at the moment it's written, with no race. |
| "persistent Appointment record associating the customer, vehicle, technician, and service bay" | The appointment is durable and references all four. The system assigns the bay and the technician. |
| "replace manual booking systems" | Correctness, meaning no double-booking, matters more than breadth of features. |

## 2. Actors

| Actor | Description |
|---|---|
| Customer (self-service) | A vehicle owner booking a service for their own vehicle. |
| Dealership staff | A service advisor booking on behalf of a customer. |

Both actors call the **same booking operation**. There are no roles, no authorization, and no
authentication at this stage (A-11).

## 3. Functional requirements

### FR-1 Request an appointment
The caller submits **customer, vehicle, service type, dealership, and desired start time**.
The request is rejected, with a specific error and no record created, when:
- a required field is missing or malformed;
- the customer, vehicle, service type, or dealership doesn't exist;
- the vehicle doesn't belong to the named customer (A-6; a data-consistency check, not authorization);
- the desired start is in the past;
- the desired start is more than 6 months after the current time (A-12);
- the interval `[start, start + duration)` falls outside the dealership's opening hours (A-8).

### FR-2 Check availability
For the interval `[start, start + duration)` at the requested dealership, where duration comes
from the service type (A-1), the system determines whether there is **at the same time**:
- a **ServiceBay** at that dealership with no confirmed appointment overlapping the interval (A-2); and
- a **Technician** at that dealership, **qualified for the service type**, with no confirmed
  appointment overlapping the interval.

Intervals are half-open, so an appointment ending at 10:00 doesn't overlap one starting at 10:00.

### FR-3 Confirm and persist
If both resources are available, the system assigns one bay and one technician (A-3, A-4) and
persists an **Appointment** with: customer, vehicle, service type, dealership, service bay,
technician, start, end, and status `Confirmed`. The confirmed appointment is returned to the caller.

The availability check and the write behave **atomically**. Concurrent requests can never both
be confirmed against the same bay, the same technician, or the same vehicle (A-7) for
overlapping intervals.

### FR-4 Reject when unavailable
If FR-2 fails, no record is created, and the response lists **every** constraint that failed:
- `NO_BAY_AVAILABLE`: no bay is free for the whole interval;
- `NO_QUALIFIED_TECHNICIAN_AVAILABLE`: no qualified technician is free for the whole interval;
- `VEHICLE_ALREADY_BOOKED`: the vehicle already has an overlapping appointment (A-7).

Under A-2 (any bay can host any service), bays and technicians are independent. If some bay is
free for the whole interval and some qualified technician is free for the whole interval, they can
always be paired. So no separate "no combined availability" outcome exists. If A-2 is relaxed,
this needs revisiting.

The exact error codes are illustrative. The API contract is defined in detailed design.

### FR-5 Retrieve an appointment
The caller can fetch a confirmed appointment by its identifier, which shows the record persisted (A-5).

## 4. Acceptance examples

Setup used below: dealership **D1** (opening hours 08:00–18:00, local time) has bays **B1** and **B2**.
Technician **T1** is qualified for *Oil Change* (60 min) and *Brake Service* (120 min). Technicians
**T2** and **T3** are qualified for *Oil Change* only.

| # | Given | When | Then | Covers |
|---|---|---|---|---|
| AC-1 | Nothing booked | Oil Change at 09:00 | Confirmed, 09:00–10:00, one bay and one of T1/T2/T3 assigned | FR-1–3 |
| AC-2 | B1+T1 booked 09:00–10:00 | Oil Change at 10:00 | Confirmed; B1 and T1 may be reused (half-open interval) | FR-2 |
| AC-3 | B1+T1 booked 09:00–10:00 | Oil Change at 09:30 | Confirmed on B2 with T2 or T3 | FR-2, I-1, I-2 |
| AC-4 | B1+T1 and B2+T2 booked 09:00–10:00 (T3 free) | Oil Change at 09:30 | Rejected `NO_BAY_AVAILABLE` even though T3 is free; nothing persisted | FR-4 |
| AC-5 | T1 booked 09:00–11:00 (on B1), B2 free | Brake Service at 09:00 | Rejected `NO_QUALIFIED_TECHNICIAN_AVAILABLE` (T2, T3 not qualified) | FR-2, I-3 |
| AC-6 | B1+T2 booked 10:00–11:00; B2+T3 booked 09:00–10:00 and 10:00–11:00; T1 free | Brake Service at 09:00 (needs 09:00–11:00) | Rejected `NO_BAY_AVAILABLE`: B1 is free at 09:00 but not for the whole duration | FR-2 "entire duration" |
| AC-7 | One bay and one qualified technician left for 14:00 | 50 requests for 14:00 arrive simultaneously (burst size from capacity C-16) | Exactly one confirmed; the other 49 rejected with an availability reason; no overlap persisted; every request gets a response, and burst latency is recorded against NFR-4 | FR-3, NFR-1, NFR-4 |
| AC-8 | Booking already confirmed for request with idempotency key K | Same request with key K is retried | Original appointment returned; no second record | NFR-3 |
| AC-13 | Request with key K was rejected `NO_BAY_AVAILABLE` | Same request retried with key K | Evaluated again as a new request: rejected `NO_BAY_AVAILABLE` again; still no record, and K is not stored | NFR-3 |
| AC-9 | Vehicle V1 booked 09:00–10:00 | Another service for V1 at 09:30 (any bay/technician) | Rejected `VEHICLE_ALREADY_BOOKED` | A-7, I-7 |
| AC-10 | — | Request with unknown dealership / start in the past / vehicle of another customer | Rejected with a specific validation error | FR-1 |
| AC-11 | — | Brake Service at 17:00 (would end 19:00) | Rejected: outside opening hours | FR-1, A-8 |
| AC-12 | Appointment A confirmed | Fetch A by ID | Returns all associations and times | FR-5 |
| AC-14 | Current time is T, where T plus 6 months falls within opening hours | Oil Change starting exactly 6 months after T; another 1 minute later | First confirmed; second rejected with a specific validation error | FR-1, A-12 |

## 5. Non-functional requirements

Targets are proposed, and stay assumptions until confirmed.

| ID | Category | Requirement | How verified |
|---|---|---|---|
| NFR-1 | Consistency (hard) | Zero double-bookings of a bay, technician, or vehicle under concurrent requests | Automated concurrent-request test (AC-7) |
| NFR-2 | Durability | `Confirmed` is returned only after the appointment is durably committed | Test: restart after confirm, record still readable |
| NFR-3 | Idempotency | A retried booking request with the same idempotency key never creates a second appointment. If the original was confirmed, the retry returns it unchanged. If it was rejected, the retry is evaluated again as a new request. The same key with a different request returns a key-reuse error | AC-8, AC-13 |
| NFR-4 | Latency | Booking p95 < 500 ms; read p95 < 300 ms, at the load from capacity estimation | Load test or timing in integration tests |
| NFR-5 | Availability / scaling | A single instance is acceptable for the assessment. The application tier holds no request state, so it could scale out | Design review |
| NFR-6 | Security | Input validated at the API boundary; error responses don't leak internals; no secrets in the repo. AuthN/AuthZ out of scope (A-11, R-1) | Code review, validation tests |
| NFR-7 | Observability | Structured logs with a correlation ID. Every booking outcome (confirmed or rejected, with reason) is logged | Inspect logs in tests |
| NFR-8 | Operability / testability | One-command local run; API-level automated tests including the concurrency test; injectable clock for time-dependent rules | CI / local test run |

## 6. Conceptual domain model

```mermaid
erDiagram
  CUSTOMER ||--o{ VEHICLE : owns
  DEALERSHIP ||--o{ SERVICE_BAY : has
  DEALERSHIP ||--o{ TECHNICIAN : employs
  TECHNICIAN }o--o{ SERVICE_TYPE : "qualified for"
  APPOINTMENT }o--|| CUSTOMER : "booked for"
  APPOINTMENT }o--|| VEHICLE : services
  APPOINTMENT }o--|| SERVICE_TYPE : "is of"
  APPOINTMENT }o--|| DEALERSHIP : "takes place at"
  APPOINTMENT }o--|| SERVICE_BAY : occupies
  APPOINTMENT }o--|| TECHNICIAN : "performed by"
```

Key attributes, with no storage detail: Service type has a **standard duration**. Dealership has
**opening hours** and a **time zone**. Appointment has **start**, **end**, and **status**.

### Invariants
| ID | Invariant |
|---|---|
| I-1 | A service bay has no two confirmed appointments with overlapping intervals. |
| I-2 | A technician has no two confirmed appointments with overlapping intervals. |
| I-3 | An appointment's technician is qualified for its service type. |
| I-4 | An appointment's bay and technician both belong to its dealership. |
| I-5 | `end = start + service type duration`. |
| I-6 | An appointment's vehicle belongs to its customer (A-6). |
| I-7 | A vehicle has no two confirmed appointments with overlapping intervals (A-7). |

## 7. Assumptions

| ID | Statement | Status | Impact if wrong |
|---|---|---|---|
| A-1 | Duration is fixed per service type (not varying by vehicle or dealership) | confirmed | Duration lookup and API change |
| A-2 | Any bay can host any service type | confirmed | Bays need capability matching, like technicians |
| A-3 | One appointment = one service type, one technician, one bay | confirmed | Multi-resource allocation needed |
| A-4 | When several bays or technicians are free, the system picks one by a deterministic rule | confirmed | Selection policy affects utilisation and fairness |
| A-5 | Retrieving an appointment by ID is in scope | confirmed | Minor |
| A-6 | The vehicle must belong to the named customer | confirmed | Validation rule removed or changed |
| A-7 | A vehicle can't be in two overlapping appointments | confirmed | One invariant removed |
| A-8 | Dealership opening hours constrain bookings; technicians work all opening hours (no shifts or leave) | confirmed | Shift modelling adds significant scope |
| A-9 | Times are stored in UTC; requests carry an explicit offset; each dealership has a time zone | confirmed | Time-handling bugs around hours and DST |
| A-10 | Reference data (dealerships, bays, technicians, qualifications, service types, customers, vehicles) is seeded; there are no admin create/update operations | confirmed | Scope grows if management operations are needed |
| A-11 | Customers and dealership staff both use the same booking operation; there are no roles, authorization, or authentication yet | confirmed | Adding auth later touches every endpoint |
| A-12 | A booking may start at most 6 months after the current time, and a start exactly 6 months ahead is accepted. The limit is 6 calendar months added to the current instant in UTC: the same day of the month and time of day, or that month's last day when it is shorter (31 August + 6 months = 28 or 29 February). It is not counted in the dealership's local calendar. The limit is a fixed value, the same for every dealership, not configuration. Capacity C-13 uses it | 6 months and fixed: confirmed (human decision 2026-12-03, replacing 30 days the same day). Calendar months in UTC rather than a fixed number of days: open | A fixed 180 or 183 days, or the dealership's local calendar (needs its time zone), or a per-dealership value |

## 8. Scope

**Out of scope:**
- **Confirmed:** user interface (API only), authentication, authorization, and roles,
  cancellation and rescheduling, and suggesting alternative times, payments, pricing, notifications, parts inventory, technician shift rostering,
  multi-service bundles, multi-technician jobs, and reporting.

**Future work** (documented so the design doesn't block it):
- Cancellation, which frees the bay and technician. The appointment status field allows states
  other than `Confirmed` later.
- Rescheduling.
- Suggesting the next available start times when a request is rejected.
- Authentication and authorization, with separate customer and staff roles.
- Technician shifts and leave (relaxes A-8).
- Bay capabilities per service type (relaxes A-2).

### Risks
- **R-1 No authentication.** Any caller can create bookings for any customer or vehicle.
  Likelihood high, impact medium for the assessment. Accepted, and listed as future work.
- **R-2 Concurrency.** A check-then-insert race causes double-booking unless the check and the
  write are atomic. Likelihood high without deliberate design, impact high. This is the main
  design risk for Phases 2 and 3, and is verified by AC-7.
- **R-3 Oversimplified scheduling.** A-1, A-2, and A-8 may not match a real dealership. Impact
  medium. Each is isolated so it can be relaxed later.
- **R-4 Time zones and DST.** Errors around opening hours and daylight-saving changes. Impact
  medium. Mitigated by A-9 and an injectable clock (NFR-8).

### Verification
- Traced every FR to a brief phrase (§1) or a numbered assumption: FR-1 ↔ brief req 1; FR-2 ↔
  req 2; FR-3 ↔ req 3; FR-4 ↔ req 2 "before confirming" (unhappy path); FR-5 ↔ A-5.
- Mapped every acceptance example to an FR, NFR, invariant, or assumption (column "Covers" in §4).
- Re-read the document against the brief to check that no technology, framework, or database is
  named.
- Not verified: NFR targets (NFR-4 numbers) are proposals until capacity estimation and human confirmation.
