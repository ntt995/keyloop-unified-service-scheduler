# API smoke tests (Postman / Newman)

Black-box tests of the main acceptance cases against a running `docker compose` stack
([ADR 0010](../../docs/adr/0010-postman-newman-smoke-tests.md)). They're optional: they aren't part
of `scripts/verify.sh`, and they don't replace the .NET tests. Expected behaviour comes from
[`api-contract.md`](../../docs/design/api-contract.md).

## Run

Start the stack from the repository root:

```bash
cp .env.example .env        # then replace every change-me value (letters and digits only)
docker compose up -d --build
```

**Terminal** (needs `curl`, Node and `npx`; the first run downloads Newman):

```bash
./scripts/api-smoke.sh
```

It waits for the API, runs the collection and exits non-zero if any check fails. Set `BASE_URL`
for another address and `API_WAIT_SECONDS` for a longer wait. Extra arguments go to Newman, for
example `./scripts/api-smoke.sh --folder "04 Idempotency"`. Read
[the tooling notes on Newman](../../docs/tooling.md) first: its dependencies have known
vulnerabilities, so run only this repo's collection with it.

**Postman app:**
1. Import `postman/scheduler.postman_collection.json` and `postman/local.postman_environment.json`.
2. Select the environment **Keyloop Scheduler - local**.
3. Run the **whole collection, in order**, with the Collection Runner. A single folder also works.
   A single request often doesn't, because it relies on the requests before it.

Steps 1 and 2 were tried in Postman's web version (2026-12-04), which needs a sign-in. The run in
step 3 couldn't reach `localhost` there without Postman's separate Desktop Agent. The desktop app
hasn't been tried yet, so only the Newman run is known to pass.

**If the API doesn't answer,** check `docker compose ps -a` and `docker compose logs api`. If its
startup failed, for example because the database was unreachable, the container has exited.
Compose doesn't restart it: fix the cause, then run `docker compose up -d`.
`./scripts/check-startup-exit.sh` checks that a failed startup ends the container.

## What it covers

| Folder | Cases |
|---|---|
| 00 Setup | The API and database answer |
| 01 Booking | AC-1 confirm, AC-12 fetch |
| 02 Overlap | AC-2 back-to-back, AC-3 overlap uses the second bay |
| 03 Unavailable | AC-4 (variant), AC-5, AC-6 (variant), AC-9 |
| 04 Idempotency | AC-8 replay, key reused for another request, AC-13 rejected key isn't stored |
| 05 Booking rules | AC-10 (unknown dealership, past start, wrong owner), AC-11 opening hours, AC-14 more than 6 months ahead |
| 06 HTTP contract | Missing key, no offset, seconds in `startAt`, `415`, unknown and malformed ID |
| 07 Concurrency smoke | AC-7: 50 requests at once for one free bay and technician |

Every booking that succeeds is checked for status, `Location`, the assigned bay and technician,
and the echoed fields and times. Every error is checked for status, media type, `code`, `type`,
`title`, `traceId`, and the exact `errors` list in order.

## Where it differs from the acceptance examples

The tests use only the public API and the seed data, which has two vehicles. The API also picks
the bay and technician itself.

- **AC-4:** the third request has to reuse a booked vehicle, so the response also lists
  `VEHICLE_ALREADY_BOOKED`. The check still shows no bay is free although T3 is.
- **AC-6:** the exact arrangement can't be made through the API. In the variant, B1 is free at
  09:00 but booked from 10:00, and B2 is booked until 09:30, so a two-hour Brake Service has no
  bay. T1, the only brake technician, is booked from 10:00 too, so both reasons are listed.
- **AC-13:** the same two-vehicle limit applies, so the rejection lists
  `VEHICLE_ALREADY_BOOKED` as well as `NO_BAY_AVAILABLE`.
- **"Nothing persisted"** (AC-4) isn't checked, because the API has no list endpoint. For AC-7,
  "no overlap persisted" is only inferred from the 50 responses.
- **AC-7:** it runs at dealership D2, which has one bay and one technician. With two vehicles,
  some rejections also list `VEHICLE_ALREADY_BOOKED`. Newman doesn't guarantee that all 50 arrive
  at the same instant, and latency isn't measured. It's a smoke check; the proof is ticket
  [T8](../../docs/plan/T8-system-verification.md).
- **AC-8:** the API has no list endpoint, so "no second record" is checked indirectly: the next
  booking for the same time still gets the second bay.

The exact AC-4 and AC-6 arrangements are in
`tests/Keyloop.Scheduler.Api.Tests/AcceptanceTests.cs`.

Not covered: `503 BUSY`, `500`, durability across a restart, and latency (T8 and T9).

## Data

Bookings must start within 6 months (requirements A-12), so the dates can't be spread far apart.
Each folder books fixed Mondays 1 to 11 weeks after the coming one. A later run on the same
database books some of the same slots, the same week or up to about 11 weeks later, and fails.
The bookings stay (the API has no cancellation). **Start each
run on a fresh database:**

```bash
docker compose down -v      # deletes the local database
docker compose up -d --build
./scripts/api-smoke.sh
```

AC-14 is checked only beyond the limit (30 weeks ahead). The exact boundary, 6 months to the
minute, needs a controlled clock: it is in `tests/Keyloop.Scheduler.Api.Tests/AcceptanceTests.cs`.
