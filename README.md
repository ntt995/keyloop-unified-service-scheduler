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
- The **Postman** desktop app, to [try the API](#try-it).

## Build and run

From the repository root:

```bash
cp .env.example .env
# Edit .env: replace each change-me with a password of your own (letters and digits only).
docker compose up --build
```

`--build` builds the API and migrator images. Compose then starts PostgreSQL, runs the migrator once
(schema, roles' grants, seed data), and starts the API on <http://localhost:8080>. Add `-d` to run
it in the background. The OpenAPI document is served at <http://localhost:8080/openapi/v1.json> and committed as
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

To compile the code without starting anything, run `dotnet build Keyloop.Scheduler.slnx` (needs the
.NET SDK).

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

The repository has a Postman collection that books appointments and checks every answer. With the
stack running, use the **Postman desktop app**. Postman's web version can't reach `localhost` without
its separate Desktop Agent.

**1. Import the collection.** In Postman, choose **Import** and select both files in
[`tests/api/postman/`](tests/api/postman):

![Postman's import screen, listing the collection and the environment](tests/api/images/postman-import.png)

**2. Choose the environment** `Keyloop Scheduler - local` at the top right. If the API isn't on port
8080, change `baseUrl` in it.

**3. Run it.** Open the collection, choose **Run**, keep all 39 requests selected, and choose
**Start run**:

![Postman's runner with all 39 requests selected](tests/api/images/postman-runner.png)

**4. Read the results.** Every check should pass. These are the results of the same collection, run
with [Newman](#api-tests-with-newman), Postman's command-line runner:

![Results: 104 of 104 checks passed, listed by folder](tests/api/images/newman-results.png)

Each run needs a fresh database, because bookings stay. Before running it again, use
`docker compose down -v` (this deletes the local database) and start the stack again.

### Example booking

This is the collection's first booking: an Oil Change for customer C1's vehicle V1 at dealership D1.
Every booking needs an `Idempotency-Key` header with a new UUID, so that a retry can't book twice.

```http
POST /appointments
Content-Type: application/json
Idempotency-Key: <a new UUID>
```

```json
{
  "customerId": "00000000-0000-7000-8000-000000000c01",
  "vehicleId": "00000000-0000-7000-8000-000000000e01",
  "serviceTypeId": "00000000-0000-7000-8000-0000000005e1",
  "dealershipId": "00000000-0000-7000-8000-000000000d01",
  "startAt": "2026-12-14T09:00:00Z"
}
```

The answer is `201 Created`, with the bay and technician that were assigned:

```json
{
  "id": "01a23f2e-8188-7b2a-ae13-46c65725fbdf",
  "status": "Confirmed",
  "customerId": "00000000-0000-7000-8000-000000000c01",
  "vehicleId": "00000000-0000-7000-8000-000000000e01",
  "dealershipId": "00000000-0000-7000-8000-000000000d01",
  "serviceType": { "id": "00000000-0000-7000-8000-0000000005e1", "code": "OIL_CHANGE", "name": "Oil Change" },
  "serviceBay": { "id": "00000000-0000-7000-8000-000000000b11", "code": "B1" },
  "technician": { "id": "00000000-0000-7000-8000-000000000a11", "code": "T1" },
  "startAt": "2026-12-14T09:00:00Z",
  "endAt": "2026-12-14T10:00:00Z"
}
```

A booking that can't be made gets an error with a stable `code` and a list of reasons. All of them
are in [`api-contract.md`](docs/design/api-contract.md) §4–§5. The seeded dealerships, customers and
vehicles are in [`data-model.md`](docs/design/data-model.md) §8.

## Test

| Check | Command | Runs in CI |
|---|---|---|
| Build, unit and integration tests | `./scripts/verify.sh` | Yes, on every pull request |
| API tests with Newman (Postman) | `./scripts/api-smoke.sh` | No, run it by hand |

### Build, unit and integration tests

```bash
./scripts/verify.sh
```

Run it before you push. The **Verify .NET** job in
[`pr-checks.yml`](.github/workflows/pr-checks.yml) runs the same script when a pull request is opened
or updated.

It restores, checks formatting, builds with warnings as errors, runs the tests (all but the opt-in
volume tests below, which show as `skipped: 3`), checks the package pins, and checks that
`docs/api/openapi.json` is current. The integration tests start their own PostgreSQL container with
Testcontainers, so Docker must be running; the Compose stack doesn't need to be.
`VERIFY_SKIP_INTEGRATION=1 ./scripts/verify.sh` runs the unit tests only.

### API tests with Newman

These send real HTTP requests to the running Compose stack and check the main acceptance examples,
including 50 simultaneous requests for one free slot. They need Node (`npx`), and a fresh database
for each run:

```bash
docker compose down -v          # deletes the local database
docker compose up -d --build
./scripts/api-smoke.sh
```

The script waits for the API, runs the Postman collection with Newman, and exits non-zero if a check
fails. If the API isn't on port 8080, set `BASE_URL`, for example
`BASE_URL=http://localhost:18080 ./scripts/api-smoke.sh`. Newman's dependencies have known
vulnerabilities ([tooling notes](docs/tooling.md)), so use it only with this repository's collection.
What the tests cover is in [`tests/api/README.md`](tests/api/README.md).

### Other checks

These aren't part of `verify.sh` or CI:

| Command | What it checks |
|---|---|
| `dotnet test --project tests/Keyloop.Scheduler.Persistence.Tests --filter-trait "Category=Volume" --explicit only` | Query plans and storage per row with 1.3 M appointments, sized for a 30-day horizon, not the 6-month one ([known limitation](docs/verification/known-limitations.md) L-17). Takes a few minutes |
| `./scripts/clean-clone-check.sh` | A fresh clone of the committed code starts with Compose and makes the [example booking](#example-booking). Set `CLEAN_CLONE_API_PORT` if port 8080 is taken |
| `./scripts/check-startup-exit.sh` | A service whose startup fails ends its container (`init: true`) |

Results, with the machine they ran on, are in
[`docs/verification/test-results.md`](docs/verification/test-results.md).

## AI Collaboration Narrative

I built this with AI coding agents, mainly Claude Code. They wrote most of the documents, code and
tests. I set the rules, made the decisions and accepted the work.

### Strategy: how I guided the AI

- **Rules first.** Before any design, I had the working rules written down in
  [`AGENTS.md`](AGENTS.md), which every agent reads. The main one: no architectural change without
  a decision record (ADR) that I have accepted.
- **One phase at a time.** Requirements, capacity, architecture, detailed design and code each needed
  my approval before the next began. The code was then split into
  [tickets](docs/plan/README.md) with acceptance criteria and test cases.
- **The AI proposed options and I chose.** Sometimes I chose differently. The AI recommended EF Core and
  running migrations when the API starts. I chose Dapper, so that every SQL statement in the booking
  transaction is visible, and a separate migration job.

### Verifying and refining its output

- **I reviewed the designs and sent them back.** One draft made the database lock timeout optional.
  PostgreSQL has no limit by default, so waiting bookings could have used up the connection pool. The
  timeout is now required, and the API won't start without it. I also had the AI remove capacity
  claims that no measurement supported.
- **We tested assumptions on a real database.** I questioned the call that takes the booking lock.
  An experiment showed that if the lock row were missing, the booking would carry on unlocked with no
  error. The call was replaced, and a test covers that case.
- **A separate AI session reviewed most tickets.** It saw the changes and the requirements, but not
  the author's reasoning. Review findings were checked too: one claimed that a test would pass without
  the code it protects. Removing that code made the test fail 5 times out of 5.

### Ensuring the final quality

- **One gate.** [`scripts/verify.sh`](scripts/verify.sh) runs locally and on every pull request. The
  integration tests use a real PostgreSQL, not a mock.
- **Tests aimed at the main risk, double booking.** When 50 requests compete for the last slot, one
  is confirmed and 49 are rejected. We also broke the code on purpose, for example by removing the
  lock, to check that the tests notice.
- **A bug found this way.** When one vehicle was booked at two dealerships at once, the losing request
  sometimes got a `500` instead of a `409`. Nothing was double-booked. 
  ([ADR 0011](docs/adr/0011-insert-deadlock-is-a-vehicle-conflict.md)).
- **Gaps are written down.** The concurrency test ticket wasn't fully finished, and one intermittent
  test failure is still unexplained. Both are in the
  [known limitations](docs/verification/known-limitations.md) (L-14, L-16).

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
