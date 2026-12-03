# Detailed Design: API Contract

- **Status:** Accepted (2026-11-29), with four details added at approval (§1, §2.2, §5.1).
  Amended 2026-12-02: §4 names the insert deadlock beside the vehicle `23P01` (human-approved; ADR 0011).
  Amended 2026-12-02: the `Retry-After` assumption settled by the human after T9 verification.
  Amended 2026-12-03: the `START_TOO_FAR_AHEAD` rule (human-approved; requirements A-12) in §2.3,
  §4, §5, §9 and §10
- **Date:** 2026-11-29
- **Depends on:** [`requirements.md`](requirements.md), [`architecture.md`](architecture.md),
  [`data-model.md`](data-model.md) (all approved)
- **Decisions this contract works within:** ADR [0003](../adr/0003-http-json-api-with-idempotency-keys.md)
  (HTTP/JSON, required `Idempotency-Key`, Problem Details),
  [0007](../adr/0007-data-access-dapper-dbup-migration-job.md) rule 4 (insert-error mapping),
  [0008](../adr/0008-openapi-document-generation.md) (OpenAPI generated from the code; **Accepted**).
- **Human decisions taken for this document (2026-11-29):** the status-code mapping in §4 and the
  error-body shape in §5; `startAt` must be a whole minute; the contract is this Markdown plus a
  generated, committed OpenAPI document (ADR 0008). At approval (2026-11-29), the human also accepted
  four details the AI had proposed in the Phase 4 plan: a duplicate property is `INVALID_JSON`;
  `null` counts as missing; unknown-property entries keep their catalogue position; and the 16 KB
  body limit.

This contract turns the outcomes already decided in `architecture.md` §3 (booking order and
failure paths) into exact HTTP. It adds one rule of its own: whole-minute start times (§2.2).
Calls marked  were made by the AI while drafting and are listed for review at the end.

---

## 1. Conventions

| Topic | Rule |
|---|---|
| Base path | `/`. No version prefix *(AI call: two endpoints, one known version; a prefix can be added later as a new contract)* |
| Media types | Requests: `application/json`. Success responses: `application/json`. Errors: `application/problem+json` (RFC 9457) |
| JSON | UTF-8, property names in `camelCase`. **Unknown request properties are rejected** with `400` *(AI call: catches client typos instead of silently ignoring a field)* |
| IDs | UUID strings. Input is accepted in any letter case. Output is always lowercase, hyphenated (`00000000-0000-7000-8000-000000000d01`) |
| Request times | RFC 3339 `date-time` **with an explicit offset** (`Z` or `±hh:mm`), as A-9 requires. A time without an offset is rejected; it is never read as server-local time |
| Response times | Always UTC, `Z`, whole seconds: `2026-06-01T08:00:00Z` |
| Authentication | None (A-11, R-1). Any caller can book and fetch. Appointment IDs are UUIDv7, so they aren't guessable (data-model §1) |
| Other paths and methods | The framework's `404` / `405`, as Problem Details. They aren't part of this contract and carry no `code` |
| Request size | A `POST /appointments` body over **16 KB** (16 384 bytes) gets the framework's `413`, as Problem Details with no `code`. A valid request is about 250 bytes |

## 2. `POST /appointments` — request an appointment (FR-1 to FR-4)

### 2.1 Headers

| Header | Required | Rule |
|---|---|---|
| `Content-Type` | Yes | `application/json`, else `415` *(AI call: the standard status, not listed in the mapping you approved)* |
| `Idempotency-Key` | Yes | A UUID. Sent either as a Structured Field string, `"8e03978e-40d5-43e8-bc93-6894a57f9324"` (the form the IETF Idempotency-Key draft defines), or bare. Compared case-insensitively *(AI call: accept both forms)*. Missing or not a UUID → `400`. The key is unique across all clients (data-model §3) |

### 2.2 Request body

```json
{
  "customerId":    "00000000-0000-7000-8000-000000000c01",
  "vehicleId":     "00000000-0000-7000-8000-0000000000e1",
  "serviceTypeId": "00000000-0000-7000-8000-0000000005a1",
  "dealershipId":  "00000000-0000-7000-8000-000000000d01",
  "startAt":       "2026-06-01T09:00:00+01:00"
}
```

| Field | Rule | Field error (`400`) |
|---|---|---|
| `customerId`, `vehicleId`, `serviceTypeId`, `dealershipId` | Required; UUID. A JSON `null` counts as missing | `REQUIRED`, `INVALID_UUID` |
| `startAt` | Required; RFC 3339 with offset; **seconds and fraction zero** (human decision). A JSON `null` counts as missing | `REQUIRED`, `INVALID_DATE_TIME`, `START_NOT_WHOLE_MINUTE` |
| any other property | Not allowed | `UNKNOWN_PROPERTY` |
| whole body | Must be a JSON object, with each property at most once. A duplicate property is rejected rather than letting the last value win | `INVALID_JSON` (no `field`) |

The whole-minute rule makes the stored start equal the requested instant exactly. PostgreSQL keeps
microseconds and .NET keeps 100 ns. Replays compare fingerprints (§6), so the two must never round
differently. Example IDs in this document are illustrative, not the seed's.

### 2.3 Processing order and how errors combine

The order is `architecture.md` §3.1. A request stops at the first stage that fails, and gets every
failure **of that stage**:

| Stage | Fails with | Lists |
|---|---|---|
| 1. Headers and body shape | `400 VALIDATION_FAILED` | Every invalid field and header |
| 2. Replay lookup on the key | `201` replay, or `422 IDEMPOTENCY_KEY_REUSED` | — |
| 3. Reference data and business rules | `422 BOOKING_REJECTED` | Every rule that failed **and could be checked** (below) |
| 4. Lock, under-lock key check, availability | `201` replay, `422 IDEMPOTENCY_KEY_REUSED`, `409 SLOT_UNAVAILABLE`, or `503 BUSY` | For `409`: every FR-4 reason |
| 5. Insert and commit | `201`, or the ADR 0007 rule 4 outcomes (§4) | — |

Stage 3 rules and when each can be checked:
- `CUSTOMER_NOT_FOUND`, `VEHICLE_NOT_FOUND`, `SERVICE_TYPE_NOT_FOUND`, `DEALERSHIP_NOT_FOUND`: always.
- `VEHICLE_NOT_OWNED_BY_CUSTOMER`: only when the customer and the vehicle both exist.
- `START_IN_PAST`: always. Rejected when `startAt` is earlier than the current time from the
  injectable clock; a start equal to "now" is accepted .
- `START_TOO_FAR_AHEAD`: always. Rejected when `startAt` is later than the injectable clock's
  current time plus 6 calendar months, counted in UTC (requirements A-12); a start exactly 6
  months ahead is accepted. It never appears together with `START_IN_PAST`. Like every stage 3 rule, it doesn't
  apply to a replay (stage 2): a confirmed booking is replayed even when its start is now beyond
  the horizon, as it is if the clock reads earlier than when the booking was made.
- `OUTSIDE_OPENING_HOURS`: only when the service type and the dealership both exist, because the
  end time and the opening hours depend on them (rule in data-model §9).

Stage 3 and stage 4 failures never appear together: availability is checked only after every
stage 3 rule passes. Within `errors`, entries follow the order of the catalogue in §5.

### 2.4 Success: `201 Created`

Headers: `Location: /appointments/{id}`. Body: the **Appointment** representation (§3.2).

**Replay.** The same key with the same request (same fingerprint, §6) returns `201` with the same
`Location` and the same body as the original. That holds even after `startAt` has passed (NFR-3,
`architecture.md` §3.4). A client can't tell a replay from the original, and doesn't need to.

**Same key, different request.** `422 IDEMPOTENCY_KEY_REUSED`. "Different" means a different
fingerprint: an equivalent start written with another offset counts as the **same** request (§6).

**Simultaneous copies of one request.** They share a dealership, so they queue on the same lock.
The first is confirmed, and the rest get the replay `201`. The IETF draft suggests `409` for "the
original request is still being processed". This API doesn't need that, because copies wait for
the original and then return its result. In this API, `409` always means `SLOT_UNAVAILABLE`.

## 3. `GET /appointments/{id}` — fetch an appointment (FR-5)

### 3.1 Responses

| Case | Status | `code` |
|---|---|---|
| Found | `200`, Appointment (§3.2) | — |
| `id` isn't a UUID | `400` | `VALIDATION_FAILED`, field error `INVALID_UUID` on `id` |
| No appointment with that ID | `404` | `APPOINTMENT_NOT_FOUND` |
| Unexpected failure | `500` | `INTERNAL_ERROR` |

### 3.2 Appointment representation

Returned by `201`, replay `201` and `200`:

```json
{
  "id": "0193a5e2-7c1b-7d4e-9f3a-2b6c8d0e1f24",
  "status": "Confirmed",
  "customerId": "00000000-0000-7000-8000-000000000c01",
  "vehicleId": "00000000-0000-7000-8000-0000000000e1",
  "dealershipId": "00000000-0000-7000-8000-000000000d01",
  "serviceType": { "id": "00000000-0000-7000-8000-0000000005a1", "code": "OIL_CHANGE", "name": "Oil Change" },
  "serviceBay":  { "id": "00000000-0000-7000-8000-0000000000b1", "code": "B1" },
  "technician":  { "id": "00000000-0000-7000-8000-0000000000f1", "code": "T1" },
  "startAt": "2026-06-01T08:00:00Z",
  "endAt":   "2026-06-01T09:00:00Z"
}
```

- Every field is always present. `endAt = startAt + duration` (I-5), in UTC.
- `status` is always `Confirmed` today. Cancellation is future work (requirements §8). Adding a
  value later is a contract change.
- Bay and technician carry their short codes, not names: no personal data is stored (data-model §1).
- `created_at` and the stored fingerprint are internal and never returned.

## 4. Outcome → status → `code`

Every outcome the design defines, traced to its source. Status codes and body shape were approved
by the human (2026-11-29).

| Outcome | Source | Status | Top-level `code` | `errors[].code` |
|---|---|---|---|---|
| Confirmed | arch §3.1 | `201` | — | — |
| Replay of a confirmed request (replay lookup or under-lock check) | arch §3.4; ADR 0007 rule 4 "same fingerprint" | `201` | — | — |
| Missing or malformed field or header | arch §3.2 row 1 | `400` | `VALIDATION_FAILED` | `REQUIRED`, `INVALID_UUID`, `INVALID_DATE_TIME`, `START_NOT_WHOLE_MINUTE`, `UNKNOWN_PROPERTY`, `INVALID_JSON`, `INVALID_IDEMPOTENCY_KEY` |
| Wrong `Content-Type` | §2.1  | `415` | `UNSUPPORTED_MEDIA_TYPE` | — |
| Key used with a different request (replay lookup, under-lock check, or `23505`/`23P01` with the key stored by another request) | arch §3.2 rows 2 and 7; ADR 0007 rule 4 | `422` | `IDEMPOTENCY_KEY_REUSED` | `IDEMPOTENCY_KEY_REUSED` (field `Idempotency-Key`) |
| Unknown reference; vehicle not the customer's; start in the past; start more than 6 months ahead; outside opening hours | arch §3.2 rows 3–4; requirements A-12 | `422` | `BOOKING_REJECTED` | `CUSTOMER_NOT_FOUND`, `VEHICLE_NOT_FOUND`, `VEHICLE_NOT_OWNED_BY_CUSTOMER`, `SERVICE_TYPE_NOT_FOUND`, `DEALERSHIP_NOT_FOUND`, `START_IN_PAST`, `START_TOO_FAR_AHEAD`, `OUTSIDE_OPENING_HOURS` |
| No bay, no qualified technician, vehicle already booked (under the lock) | arch §3.2 row 5; FR-4 | `409` | `SLOT_UNAVAILABLE` | `NO_BAY_AVAILABLE`, `NO_QUALIFIED_TECHNICIAN_AVAILABLE`, `VEHICLE_ALREADY_BOOKED` |
| `23P01` on the vehicle constraint, or `40P01` (deadlock) raised by the insert, key not stored (other dealership won, or is about to) | arch §3.2 row 6 and the deadlock row; ADR 0007 rule 4; ADR 0011 | `409` | `SLOT_UNAVAILABLE` | `VEHICLE_ALREADY_BOOKED` |
| Lock timeout (`55P03`) | arch §3.2 "Lock"; ADR 0007 rule 4 | `503` + `Retry-After: 1` | `BUSY` | — |
| `23P01` on bay or technician (lock-protocol bug); `23505` with the key not stored; any `_fk`/`_ck` violation; missing lock row; datastore down; HTTP request timeout; anything unexpected | arch §3.2 rows 8, 10; ADR 0007 rule 4; data-model §6, §10.2 | `500` | `INTERNAL_ERROR` | — |
| Fetch: found / malformed ID / not found | arch §3.5 | `200` / `400` / `404` | — / `VALIDATION_FAILED` / `APPOINTMENT_NOT_FOUND` | — / `INVALID_UUID` / — |

**HTTP request timeout** : the 15 s request timeout (data-model §10.2) returns
`500 INTERNAL_ERROR` as Problem Details, not the middleware's default bare `504`. By design the
database limits fire first (lock 3 s < Command Timeout 10 s < HTTP 15 s). So if this timeout
fires, something unplanned happened, such as waiting for a pooled connection. That matches the
current answer to DM-1: pool exhaustion is a generic server error until the pool-exhaustion test
decides otherwise.

**Cancellation in the booking path** : the database calls in the booking transaction
(data-model §5, statements 4–10) don't take the request's cancellation token, whether it comes
from the timeout or from a client disconnect. They're bounded by `lock_timeout` and the Command
Timeout (ADR 0007 rule 2a). That way a booking is never cancelled between `COMMIT` and its
result. If the client is gone or timed out, the booking either commits or rolls back on its own,
and a retry with the same key returns the stored result (§2.4). Reads (statements 1–3, and fetch
by ID) may honour the token.

`Retry-After: 1` : a burst clears in about a second (data-model §10.2), and the lock
timeout is 3 s. A retry with the same key is evaluated again as a new booking, because nothing was
stored for the busy attempt (Q-1, Option A).

## 5. Error body and catalogue

### 5.1 Shape

Every error this contract defines is a Problem Details object with three extension members:

```json
{
  "type": "/problems/slot-unavailable",
  "title": "The requested time is not available",
  "status": 409,
  "detail": "No service bay and no qualified technician are free for the whole service duration.",
  "code": "SLOT_UNAVAILABLE",
  "errors": [
    { "code": "NO_BAY_AVAILABLE" },
    { "code": "NO_QUALIFIED_TECHNICIAN_AVAILABLE" }
  ],
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"
}
```

| Member | Rule |
|---|---|
| `type` | A stable, relative URI per problem type, `/problems/<kebab-code>` . RFC 9457 allows relative and non-resolvable type URIs, and recommends absolute ones "when possible". There's no public host to anchor one yet. Clients branch on `code`, not `type` |
| `title` | Fixed per `code`; never contains request data |
| `status` | Same as the HTTP status |
| `detail` | Plain-language explanation built only from the failed reasons. Never SQL, constraint names, exception text or stack traces (NFR-6) |
| `code` | Stable top-level code (§5.2) |
| `errors` | **Always present**, possibly empty. Each entry has `code`, plus `field` when it concerns one request field or header (`vehicleId`, `startAt`, `Idempotency-Key`, `id`) |
| `traceId` | Correlation ID of the request (NFR-7), on every error (§7) |

Clients must ignore extension members they don't know (RFC 9457 §3.2). New members can therefore
be added without breaking clients.

**`field` and order** :

| Entry code | `field` |
|---|---|
| `REQUIRED`, `INVALID_UUID`, `INVALID_DATE_TIME`, `START_NOT_WHOLE_MINUTE` | The request field, or `Idempotency-Key` for a missing key (`REQUIRED`) |
| `INVALID_IDEMPOTENCY_KEY`, `IDEMPOTENCY_KEY_REUSED` | `Idempotency-Key` |
| `UNKNOWN_PROPERTY` | The property name as sent, cut to 64 characters (JSON-encoded, so echoing it is safe) |
| `INVALID_JSON` | none |
| `CUSTOMER_NOT_FOUND` / `VEHICLE_NOT_FOUND` / `SERVICE_TYPE_NOT_FOUND` / `DEALERSHIP_NOT_FOUND` | `customerId` / `vehicleId` / `serviceTypeId` / `dealershipId` |
| `VEHICLE_NOT_OWNED_BY_CUSTOMER`, `VEHICLE_ALREADY_BOOKED` | `vehicleId` |
| `START_IN_PAST`, `START_TOO_FAR_AHEAD`, `OUTSIDE_OPENING_HOURS` | `startAt` |
| `NO_BAY_AVAILABLE`, `NO_QUALIFIED_TECHNICIAN_AVAILABLE` | none (they're about the slot, not one field) |

Entries are sorted by code, in catalogue order (§5.2). Entries with the same code are then sorted
by field in this order: `customerId`, `vehicleId`, `serviceTypeId`, `dealershipId`, `startAt`,
`Idempotency-Key`. `UNKNOWN_PROPERTY` entries keep their catalogue position (after `INVALID_JSON`,
before `REQUIRED`); among themselves, they follow the order the properties appear in the body.

### 5.2 Catalogue

| `code` | Status | `type` | `title` |
|---|---|---|---|
| `VALIDATION_FAILED` | 400 | `/problems/validation-failed` | The request is not valid |
| `UNSUPPORTED_MEDIA_TYPE` | 415 | `/problems/unsupported-media-type` | The request body must be JSON |
| `BOOKING_REJECTED` | 422 | `/problems/booking-rejected` | The booking breaks one or more booking rules |
| `IDEMPOTENCY_KEY_REUSED` | 422 | `/problems/idempotency-key-reused` | The idempotency key was already used for a different request |
| `SLOT_UNAVAILABLE` | 409 | `/problems/slot-unavailable` | The requested time is not available |
| `BUSY` | 503 | `/problems/busy` | The dealership is busy; retry shortly |
| `APPOINTMENT_NOT_FOUND` | 404 | `/problems/appointment-not-found` | The appointment does not exist |
| `INTERNAL_ERROR` | 500 | `/problems/internal-error` | An unexpected error occurred |

Entry codes (`errors[].code`), in the order they're listed:
- `400`: `INVALID_JSON`, `UNKNOWN_PROPERTY`, `REQUIRED`, `INVALID_UUID`, `INVALID_DATE_TIME`,
  `START_NOT_WHOLE_MINUTE`, `INVALID_IDEMPOTENCY_KEY`.
- `422 BOOKING_REJECTED`: `CUSTOMER_NOT_FOUND`, `VEHICLE_NOT_FOUND`, `VEHICLE_NOT_OWNED_BY_CUSTOMER`,
  `SERVICE_TYPE_NOT_FOUND`, `DEALERSHIP_NOT_FOUND`, `START_IN_PAST`, `START_TOO_FAR_AHEAD`,
  `OUTSIDE_OPENING_HOURS`.
- `409`: `NO_BAY_AVAILABLE`, `NO_QUALIFIED_TECHNICIAN_AVAILABLE`, `VEHICLE_ALREADY_BOOKED`. These
  are the FR-4 codes, now fixed.

Codes are part of the contract: renaming or removing one is a breaking change; adding one is not.

## 6. Request fingerprint

`appointment.request_fingerprint` (data-model §3) is SHA-256 over a canonical UTF-8 string. Five
lines are joined with `\n` (LF), with no trailing newline and no BOM:

```
keyloop-booking-v1
<customerId>
<vehicleId>
<serviceTypeId>
<dealershipId>
<startAt as UTC, yyyy-MM-ddTHH:mm:ssZ>
```

- UUIDs are lowercase, hyphenated, 36 characters. The start is converted to UTC first; seconds are
  always `00` (§2.2).
- The first line versions the layout. A future layout uses a new tag, and old rows keep their old
  fingerprints.
- The idempotency key is not part of the fingerprint; it's the lookup key.
- The result is 32 bytes, which `appointment_fingerprint_ck` enforces.

**Test vectors** (illustrative IDs from §2.2):

| Input | Canonical string, line 6 | SHA-256 (hex) |
|---|---|---|
| §2.2 body, `startAt` `2026-06-01T09:00:00+01:00` | `2026-06-01T08:00:00Z` | `e4c0b2ca893afab20a9bc4404736c28eebb41d20f0b159858ff3fab49a01581e` |
| Same, with `startAt` `2026-06-01T08:00:00Z` and the IDs in upper case | `2026-06-01T08:00:00Z` | `e4c0b2ca893afab20a9bc4404736c28eebb41d20f0b159858ff3fab49a01581e` (same request) |
| Same, with `vehicleId` `…0000000000e2` | `2026-06-01T08:00:00Z` | `b08652420028b00a91213bb4d1f4286a100b0930f1f3f865a8e081f5fd58c516` (different request) |

The canonical string for vector 1 is 187 bytes.

## 7. Correlation ID (NFR-7)

 The correlation ID is the request's W3C trace context, which ASP.NET Core creates for
each request:
- If the client sends a valid `traceparent` header, that trace continues. Otherwise a new trace
  starts.
- Every error body carries it as `traceId`. ASP.NET Core's default Problem Details use the same
  member name and format (Microsoft Learn shows `"traceId":"00-…-00"` on the default 500
  response). The API sets it explicitly on every problem it writes, so it doesn't depend on which
  code path produced the error.
- Every log line for the request carries the same trace ID, including the booking-outcome event in
  `architecture.md` §7.
- Successful responses don't carry it: the appointment ID and the idempotency key already identify
  the request in the logs.

## 8. OpenAPI document

Per [ADR 0008](../adr/0008-openapi-document-generation.md), once it's accepted:
- An OpenAPI 3.1 document, `v1`, generated from the endpoints. It's served at
  `GET /openapi/v1.json` and committed at `docs/api/openapi.json` by the build.
- **This Markdown is the reference for behaviour.** The OpenAPI document describes shapes and
  status codes. It can't express ordering, "every failed reason is listed", or replay rules. If
  the two disagree, that's a bug, and the Phase 4 contract-agreement test (ADR 0008) fails.
- **What the document must describe** . The request is parsed by hand (§2.2–2.3: every
  field error collected, unknown properties rejected, `startAt` checked explicitly). So the schema
  can't come from default model binding, and is declared from code:
  - The request schema comes from the same C# request type the parser fills after validation,
    declared as the endpoint's accepted body.
  - `Idempotency-Key` is a required header parameter on the POST operation.
  - Every error status refers to **one** problem schema: Problem Details plus `code`, `errors`
    (`code`, optional `field`) and `traceId`. Error responses never use the generic Problem
    Details schema.

  The contract-agreement test checks: the status codes per operation (§4), the request properties
  equal the §2.2 fields, the header is present and required, the Appointment schema matches §3.2,
  and every error response uses the problem schema.

If ADR 0008 is rejected, this document stands alone as the contract (Option A in that ADR).

## 9. Acceptance examples → expected response

With the seed setup (data-model §8):

| AC | Expected |
|---|---|
| AC-1 | `201`; `09:00–10:00` local; bay B1, technician T1 (data-model §10.4) |
| AC-2 | `201`; B1 and T1 reused |
| AC-3 | `201`; B2 with T2 |
| AC-4 | `409 SLOT_UNAVAILABLE`, `errors` = [`NO_BAY_AVAILABLE`] |
| AC-5 | `409 SLOT_UNAVAILABLE`, `errors` = [`NO_QUALIFIED_TECHNICIAN_AVAILABLE`] |
| AC-6 | `409 SLOT_UNAVAILABLE`, `errors` = [`NO_BAY_AVAILABLE`] |
| AC-7 | One `201`; 49 × `409 SLOT_UNAVAILABLE` with an availability reason; no `503` while T stays within the assumption in data-model §10.2 |
| AC-8 | `201` with the original body and `Location`; one row |
| AC-9 | `409 SLOT_UNAVAILABLE`, `errors` = [`VEHICLE_ALREADY_BOOKED`] |
| AC-10 | `422 BOOKING_REJECTED` with `DEALERSHIP_NOT_FOUND` / `START_IN_PAST` / `VEHICLE_NOT_OWNED_BY_CUSTOMER` respectively |
| AC-11 | `422 BOOKING_REJECTED`, `errors` = [`OUTSIDE_OPENING_HOURS`] |
| AC-12 | `200`, Appointment (§3.2) matching the `201` body |
| AC-13 | `409 SLOT_UNAVAILABLE` [`NO_BAY_AVAILABLE`] again; no row; the key isn't stored |
| AC-14 | `201` for the start exactly 6 months ahead; `422 BOOKING_REJECTED`, `errors` = [`START_TOO_FAR_AHEAD`, field `startAt`] one minute later |

## 10. Tests this contract adds to Phase 4

The tests already listed in ADRs 0003, 0005, 0007, 0008 and data-model §12 stay. They're stated
without naming a tool. The test stack (test host, real PostgreSQL, setting the clock) is the later
Phase 3 test-strategy decision. Minimal APIs vs controllers, and the project layout, are Phase 3
item 5. This contract doesn't depend on either. It adds:
- **Status and body per outcome:** one API test per row of §4, asserting status, `code`, `errors`
  (codes, fields, order), `type` and `title`, plus `Location` for `201` and `Retry-After` for
  `503`.
- **Validation:** each field rule in §2.2, including `startAt` without an offset (must be `400`,
  never read as local time), `09:00:30Z` and `09:00:00.5Z` (`START_NOT_WHOLE_MINUTE`), an unknown
  property, and the key in quoted, bare, upper-case and malformed forms.
- **Combined failures:** stage 3 lists every checkable rule (e.g. unknown service type plus start
  in the past gives both codes, and no `OUTSIDE_OPENING_HOURS`); a request failing stage 3 never
  reports availability.
- **Fingerprint vectors:** the three vectors in §6 as unit tests; a replay with the
  `+01:00` / `Z` variant returns the original `201`.
- **Start equal to now:** with the injectable clock at exactly `startAt`, the booking is not
  rejected as `START_IN_PAST`.
- **Start exactly 6 months ahead:** with the injectable clock 6 months before `startAt`, the
  booking is not rejected as `START_TOO_FAR_AHEAD`; one minute later, it is. A replay of a
  confirmed booking with the clock set earlier, so its start is beyond the horizon, is still `201`. Month ends: with the clock at
  31 August, a start on 28 February (29 in a leap year) at the same time is accepted and 1 March is
  rejected.
- **No leaks (NFR-6):** for every error response, the body contains no SQL keywords, constraint
  names (`_no_overlap`, `_fk`, `_uq`, `_ck`), exception type names or stack frames; `traceId`
  is present.

### Assumptions
- ASP.NET Core's default JSON binding for `DateTimeOffset` might accept a time without an offset
  and assume server-local time. So `startAt` is parsed and checked explicitly, never through the
  default binding — status: confirmed (T6, 2026-11-30: with `TZ=America/New_York`,
  `System.Text.Json` read `2027-07-11T09:00:00` as `-04:00`; the parser rejects it)
- The default Problem Details `traceId` format (`00-…-00`) matches what the API writes explicitly
  — status: confirmed (T6, 2026-11-30: the framework's `404` and `413` and the API's own problems
  all carried `00-<32 hex>-<16 hex>-00`)
- Bursts clear within about 1 s, so `Retry-After: 1` is sensible — status: confirmed for the tested
  workload (human, 2026-12-02; [test-results
  §9](../verification/test-results.md#9-status-of-the-open-assumptions-t9-ac-8): every burst cleared
  in under 1 s, worst 596 ms). `Retry-After: 1` is a recommendation to the client, not a guarantee
  of when the service recovers
- ADR 0008 is accepted; if not, §8 falls away and the rest stands — status: confirmed (ADR 0008
  accepted 2026-11-29; the §8 contract-agreement test runs from T7, `OpenApiDocumentTests`)

### Risks
- **Clients treat `409` as "retry the same request".** Medium likelihood, low impact: the retry
  gets `409` again. Mitigation: `title`/`detail` say the time isn't available; `503` is the only
  retryable status.
- **Default framework errors bypass the contract shape** (binding failures, `415`, unhandled
  exceptions). Medium likelihood, medium impact (a leaked detail or missing `code`). Mitigation:
  every error goes through one Problem Details writer; the §10 no-leak test covers each status.
- **Fingerprint layout changed by accident** would turn retries into `422` key-reuse errors.
  Low likelihood, high impact for affected clients. Mitigation: the versioned layout and the §6
  vectors as unit tests.

### Verification
- Traced: every row of `architecture.md` §3.2, every row of ADR 0007 rule 4's mapping, and the
  data-model §6 rows to exactly one line of §4; every AC-1 to AC-13 to an expected response (§9); AC-14 added 2026-12-03.
- Ran (2026-11-29), fingerprint vectors computed two independent ways:
  - shell: `printf '%s' "<canonical string>" | shasum -a 256` gave vector 1 `e4c0b2ca…581e` and
    vector 3 `b0865242…c516`, with 187 canonical bytes (recomputed 2026-11-29 after the layout tag
    was renamed from `usc-booking-v1` to `keyloop-booking-v1`; the old vectors were reproduced first
    to confirm the method);
  - Python 3.9.6 (`hashlib`, `uuid`, `datetime`), building the canonical string from the
    `+01:00` input and from the upper-case `Z` input: both gave `e4c0b2ca…581e`, 32-byte digest.
- Checked against sources (2026-11-29):
  - IETF `draft-ietf-httpapi-idempotency-key-header-09` (active), via web-fetch: `400` for a
    missing key, `422` for reuse with a different payload, `409` for a concurrent in-flight request;
    the value is a Structured Field string; Problem Details used in its examples.
  - RFC 9457 §3.1.1 and §3.2: relative and non-resolvable `type` allowed, absolute recommended;
    clients must ignore unknown extensions.
  - RFC 9110 §15.6.4 and §10.2.3: `503` for temporary overload, `Retry-After` as delay-seconds.
  - Microsoft Learn: Problem Details in ASP.NET Core (`AddProblemDetails`, `CustomizeProblemDetails`,
    default `traceId` on the exception response); OpenAPI facts as listed in ADR 0008.
- Not verified: `DateTimeOffset` default binding behaviour; that every framework-produced problem
  carries `traceId`; the generated OpenAPI document (no code yet). Each is a Phase 4 test in §10
  or ADR 0008.
