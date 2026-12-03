# The Unified Service Scheduler

An HTTP API that books vehicle service appointments at dealerships. A booking is confirmed only if
a service bay **and** a technician qualified for the service are both free for the whole service,
and the confirmed appointment links the customer, vehicle, bay and technician. Concurrent requests
for the same resources can't double-book them.

It is the answer to [`docs/assessment-brief.md`](docs/assessment-brief.md). The scope decisions
(API only, no authentication, seeded reference data) are in
[`docs/design/requirements.md`](docs/design/requirements.md).

**Stack:** .NET 10 Minimal API, PostgreSQL 18, Dapper and Npgsql, DbUp migrations, Docker Compose.

## Prerequisites

- **Docker** with Docker Compose. Running the system needs nothing else.
- **.NET SDK 10.0.201** or a later 10.0 SDK ([`global.json`](global.json)) for the tests:
  `scripts/verify.sh` builds and tests on your machine, and its integration tests start their own
  PostgreSQL in Docker.
- `curl` for the examples below.

## Run

From the repository root:

```bash
cp .env.example .env
# Edit .env: replace each change-me with a password of your own (letters and digits only).
docker compose up --build
```

Compose starts PostgreSQL, runs the migrator once (schema, roles' grants, seed data), then starts
the API on <http://localhost:8080>. Add `-d` to run it in the background. The OpenAPI document is
served at <http://localhost:8080/openapi/v1.json> and committed as
[`docs/api/openapi.json`](docs/api/openapi.json).

**If port 8080 is taken,** create `docker-compose.override.yml` next to `docker-compose.yml`
(it's git-ignored; Compose 2.24.4 or later reads `!override`), and use that port instead of 8080
in every URL in this README, the OpenAPI one above included:

```yaml
services:
  api:
    ports: !override
      - "18080:8080"
```

To stop: `docker compose down`. To also delete the database: `docker compose down -v`. The
database's passwords are set only when its volume is created, so after changing `.env` run
`docker compose down -v` first.

If the API doesn't answer, look at `docker compose ps -a` and `docker compose logs api`. An API
whose startup failed (for example, because the database wasn't reachable) exits and isn't
restarted: fix the cause, then run `docker compose up -d` again. The first two lines of the API's
and the migrator's logs are expected: `Cannot load library libgssapi_krb5.so.2` and
`Error: libgssapi_krb5.so.2: cannot open shared object file: No such file or directory`. The .NET
base image has no Kerberos library, and nothing here uses Kerberos. The API also logs an information
line starting `No action descriptors found` on the first request; requests are served normally.

## Try it

The seed data has fixed IDs, all listed in
[`0003_seed_reference_data.sql`](src/Keyloop.Scheduler.Migrator/Scripts/0003_seed_reference_data.sql)
(described in [`data-model.md`](docs/design/data-model.md) §8). Dealership **D1**
(`…0d01`, `Europe/London`) is open Monday to Saturday 08:00–18:00, with bays B1 and B2 and
technicians T1 (Oil Change and Brake Service), T2 and T3 (Oil Change). Customer **C1** (`…0c01`)
owns vehicle **V1** (`…0e01`).

A booking must start in the future and at most 6 months ahead, so the examples use next Monday.
Times need an offset; these use UTC. 09:00 UTC is 09:00 in London in winter and 10:00 in summer,
inside D1's hours either way. Every booking also needs an `Idempotency-Key` header holding a new
UUID. Set both once, in the shell you run the examples from. The first `date` is for macOS and the
second for Linux; `uuidgen` falls back to the kernel's UUID file where it isn't installed:

```bash
DAY=$(date -u -v+1d -v+mon +%F 2>/dev/null || date -u -d 'next monday' +%F)
KEY=$(uuidgen 2>/dev/null || cat /proc/sys/kernel/random/uuid)
```

**Book** an Oil Change for V1 at D1, 09:00 UTC next Monday:

```bash
curl -i -X POST http://localhost:8080/appointments \
  -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $KEY" \
  --data @- <<EOF
{
  "customerId": "00000000-0000-7000-8000-000000000c01",
  "vehicleId": "00000000-0000-7000-8000-000000000e01",
  "serviceTypeId": "00000000-0000-7000-8000-0000000005e1",
  "dealershipId": "00000000-0000-7000-8000-000000000d01",
  "startAt": "${DAY}T09:00:00Z"
}
EOF
```

It answers `201 Created`, with `Location: /appointments/<id>`, and the appointment (formatted
here, for `DAY=2026-12-07`; the API sends it on one line). The `id` is new for each key; the bay
and technician are the first free ones (B1 and T1 when nothing else is booked):

```http
HTTP/1.1 201 Created
Content-Type: application/json; charset=utf-8
Location: /appointments/01a23514-40c2-7b37-983c-15b75f2c038d
```

```json
{
  "id": "01a23514-40c2-7b37-983c-15b75f2c038d",
  "status": "Confirmed",
  "customerId": "00000000-0000-7000-8000-000000000c01",
  "vehicleId": "00000000-0000-7000-8000-000000000e01",
  "dealershipId": "00000000-0000-7000-8000-000000000d01",
  "serviceType": { "id": "00000000-0000-7000-8000-0000000005e1", "code": "OIL_CHANGE", "name": "Oil Change" },
  "serviceBay": { "id": "00000000-0000-7000-8000-000000000b11", "code": "B1" },
  "technician": { "id": "00000000-0000-7000-8000-000000000a11", "code": "T1" },
  "startAt": "2026-12-07T09:00:00Z",
  "endAt": "2026-12-07T10:00:00Z"
}
```

Sending the **same request with the same key** again (run the command above a second time, in
the same shell) returns the same `201` and body: a client can retry safely. The same key with a
different body, for example the command above with `"startAt": "${DAY}T11:00:00Z"`, gets
`422 IDEMPOTENCY_KEY_REUSED`. For a new booking, set `KEY` again first.

**Fetch** it, with the `id` from the response:

```bash
curl -i http://localhost:8080/appointments/<id>
```

It returns `200` and the same body.

**A booking that can't be made.** The same vehicle at an overlapping time, with a new key:

```bash
KEY=$(uuidgen 2>/dev/null || cat /proc/sys/kernel/random/uuid)
curl -i -X POST http://localhost:8080/appointments \
  -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $KEY" \
  --data @- <<EOF
{
  "customerId": "00000000-0000-7000-8000-000000000c01",
  "vehicleId": "00000000-0000-7000-8000-000000000e01",
  "serviceTypeId": "00000000-0000-7000-8000-0000000005e1",
  "dealershipId": "00000000-0000-7000-8000-000000000d01",
  "startAt": "${DAY}T09:30:00Z"
}
EOF
```

V1 is already booked from 09:00 to 10:00, so this gets `409 Conflict`, even though bay B2 and
technician T2 are free:

```http
HTTP/1.1 409 Conflict
Content-Type: application/problem+json
```

```json
{
  "type": "/problems/slot-unavailable",
  "title": "The requested time is not available",
  "status": 409,
  "detail": "The vehicle already has an appointment that overlaps this time.",
  "code": "SLOT_UNAVAILABLE",
  "errors": [{ "code": "VEHICLE_ALREADY_BOOKED", "field": "vehicleId" }],
  "traceId": "00-b62fe599b414fb0bcc36b9773e60e879-761abf6d46130887-00"
}
```

A start more than 6 months ahead gets `422 BOOKING_REJECTED` with `START_TOO_FAR_AHEAD`, and one
in the past gets `START_IN_PAST`. Every error is `application/problem+json` with a stable `code`,
and a list of reasons in `errors`.
The full list of statuses and codes is in [`api-contract.md`](docs/design/api-contract.md) §4–§5.

For more cases, the Postman collection in [`tests/api/`](tests/api/README.md) runs the main
acceptance examples against the running stack. It needs a fresh database each run.

## Test

```bash
./scripts/verify.sh
```

This is the gate that CI runs too. It restores, checks formatting, builds with warnings as errors,
runs the tests (all but the opt-in volume tests below, which show as `skipped: 3`), checks the package pins, and checks that `docs/api/openapi.json` is current. The
integration tests start their own PostgreSQL container with Testcontainers, so Docker must be
running; the Compose stack doesn't need to be. `VERIFY_SKIP_INTEGRATION=1 ./scripts/verify.sh`
runs the unit tests only.

Other checks, not part of the gate:

| Command | What it checks |
|---|---|
| `dotnet test --project tests/Keyloop.Scheduler.Persistence.Tests --filter-trait "Category=Volume" --explicit only` | Query plans and storage per row with 1.3 M appointments, sized for a 30-day horizon, not the 6-month one ([known limitation](docs/verification/known-limitations.md) L-17). Takes a few minutes |
| `./scripts/clean-clone-check.sh` | A fresh clone of the committed code starts with Compose and books the example above. Set `CLEAN_CLONE_API_PORT` if port 8080 is taken |
| `./scripts/check-startup-exit.sh` | A service whose startup fails ends its container (`init: true`) |
| `./scripts/api-smoke.sh` | The Postman collection against a running stack on a fresh database ([`tests/api/`](tests/api/README.md)) |

Results, with the machine they ran on, are in
[`docs/verification/test-results.md`](docs/verification/test-results.md).

## Layout

```
src/
  Keyloop.Scheduler.Api          HTTP endpoints, request parsing, Problem Details, startup checks
  Keyloop.Scheduler.Application  the booking use case and its ports
  Keyloop.Scheduler.Domain       scheduling rules: interval, opening hours, allocation, fingerprint
  Keyloop.Scheduler.Persistence  all SQL and the booking transaction
  Keyloop.Scheduler.Migrator     one-shot job: schema, grants, seed data
tests/                           a test project for each src project except the Migrator, plus
                                 TestSupport and the Postman collection (tests/api)
deploy/                          Dockerfiles and the PostgreSQL init script
scripts/                         verify.sh and the checks above
docs/                            design, ADRs, plan, verification
```

What each project may reference and the main interfaces are in
[`code-layout.md`](docs/design/code-layout.md).

## Design

| Document | Contents |
|---|---|
| [`requirements.md`](docs/design/requirements.md) | Requirements, acceptance examples, assumptions |
| [`capacity.md`](docs/design/capacity.md) | Load and storage estimate |
| [`architecture.md`](docs/design/architecture.md) | Components, flows, concurrency, failure modes |
| [`data-model.md`](docs/design/data-model.md) | Schema, constraints, the booking transaction, roles |
| [`api-contract.md`](docs/design/api-contract.md) | Endpoints, statuses, error codes, idempotency |
| [`code-layout.md`](docs/design/code-layout.md) | Projects and interfaces |
| [`system-design.pdf`](docs/design/system-design.pdf) | A 7-page summary for reading, exported on 2026-12-03 from the documents above. It is a snapshot, not a source: where it differs from them or from the ADRs, they win. Known gap: its business-rule row leaves out the 6-month horizon (`START_TOO_FAR_AHEAD`, [`api-contract.md`](docs/design/api-contract.md) §2.3) |
| [`docs/adr/`](docs/adr/README.md) | Architecture decisions, 0001–0012 |
| [`docs/plan/`](docs/plan/README.md) | Implementation tickets T0–T9 |
| [`docs/verification/`](docs/verification/test-results.md) | Test results and [known limitations](docs/verification/known-limitations.md) |
| [`docs/ai-collaboration.md`](docs/ai-collaboration.md) | How the work was done with AI, decision by decision |

How bookings stay correct under concurrency, in short: each booking takes a per-dealership row lock,
reads what is busy, picks a bay and technician, and inserts, all in one transaction. Exclusion
constraints in PostgreSQL reject any overlap that gets past the lock
([ADR 0005](docs/adr/0005-concurrency-per-dealership-lock-plus-exclusion-constraints.md)).
