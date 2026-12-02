# Known limitations

- **Date:** 2026-12-02 (T9, Phase 5 hand-off)
- **Scope:** what the delivered system doesn't do or doesn't guarantee, and why. Test evidence is in
  [`test-results.md`](test-results.md). Each item links to the decision or finding it comes from.

## By design (agreed scope)

| # | Limitation | Source | What it means |
|---|---|---|---|
| L-1 | **No authentication or authorisation** | requirements A-11, R-1, NFR-6 | Any caller can book for any customer and vehicle, and read any appointment whose ID it knows. Adding it later touches every endpoint |
| L-2 | **One application instance** | NFR-5, capacity §3, ADR 0001 | Compose runs one API and one PostgreSQL. The API holds no request state, so it could scale out, but that isn't tested. Datastore capacity at the peak rates of capacity §2.2 isn't measured |
| L-3 | **Fixed durations, no shifts** | A-1, A-8 | A service type always takes the same time. A technician is available for all opening hours: no shifts, breaks or leave |
| L-4 | **No cancellation or rescheduling** | requirements §8 | A confirmed appointment stays confirmed. `status` allows other values later (data-model) |
| L-5 | **No suggestions when nothing is free** | requirements §8 | A rejected booking gets the reasons, not alternative times |
| L-6 | **Reference data is seeded only** | A-10 | Two dealerships, three bays, four technicians, two customers. No API manages them |
| L-7 | **Appointments are never purged** | capacity C-12, R-6 | Retention is 3 years, but nothing removes older rows. At design scale that is ~48 GB after 3 years (capacity §2.5) |
| L-8 | **Local runtime only** | ADR 0006 | Docker Compose on one machine. No hosting target, TLS, backups or monitoring |

## Found in verification

| # | Limitation | Evidence | Status |
|---|---|---|---|
| L-9 | **Pool exhaustion answers `500`, not `503`.** When every pooled connection is busy for longer than Npgsql's `Timeout` (5 s), the waiting request gets `500 INTERNAL_ERROR`. Npgsql's exception can't be told apart from a command timeout without parsing its message | test-results §4 "DM-1 input", T8-15 | **Open: DM-1** (data-model §13). The recommendation is to keep `500`. Not reached with the shipped settings in T8's runs (pool 80; 100 requests with both locks stuck gave only `503`) |
| L-10 | **`lock_timeout` doesn't bound a queued booking's total wait.** It applies to each lock acquisition. A booking behind another waits twice: about 2 × 3 s at the shipped setting. The start-up check enforces only lock timeout < command timeout, so a valid configuration (lock 2 s, command 3 s) can give `500` instead of `503` | test-results §4 "F-1" | **Open: F-1.** Safe at the shipped values: 2 × 3 s < 10 s command timeout. A fix changes accepted concurrency rules (ADR 0007), so it needs a decision |
| L-11 | **A rare `409` that a retry would turn into `201`.** Two bookings for one vehicle at two dealerships can deadlock in PostgreSQL's exclusion check. The loser is told `VEHICLE_ALREADY_BOOKED`, even if the winner then fails | ADR 0011, test-results §4 "BUG-1" | Accepted (ADR 0011). Its assumption that callers accept this is still open |
| L-12 | **Latency is measured on a laptop, in process.** NFR-4's p95 numbers come from an Apple M3 under load, with the API in process (no network) | test-results §1, §3; ADR 0009 decision 6 | Evidence for that machine, not a production guarantee. T8-14 wasn't repeated on an idle machine |
| L-13 | **The `init: true` check is manual.** `scripts/check-startup-exit.sh` proves a crashed .NET service ends its container. It needs Docker and `.env`, builds both images, and isn't in `verify.sh` or CI | T9 AC 9; human decision 2026-11-30 | A change that drops `init: true` passes CI. Run the script before a release |
| L-14 | **T8 wasn't finished.** Its interim results are used as final at the human's request (2026-12-02): T8-01 may not contend (it passed without the lock in one mutation run); the measured Release runs (test-results §1–3) and the mutation checks weren't repeated after the BUG-1 fix, though the pass/fail suite ran on it 3 times in `verify.sh` during T9 (2 passed, 1 failed on T8-15, F-T9-2); and T8 had no separate review | test-results §6, §7 | Accepted for hand-off. The list of what is left is in test-results §7 |
| L-15 | **Durability is tested with a clean restart only.** T9-01 stops PostgreSQL gracefully and starts it again. A crash (power loss, `SIGKILL`) relies on PostgreSQL's write-ahead log with `synchronous_commit = on`. T9-01 runs on a server with that setting and `fsync` on, as in Compose, and asserts them, but doesn't simulate a crash. The other integration tests run with both off (Testcontainers' default), which is fine for what they test | T9-01 | Accepted. The settings are the image defaults; nothing in the repo changes them |
| L-16 | **A waiting booking was once cancelled by PostgreSQL ("user request") and got `500`.** In one `verify.sh` run, T8-15's second lock waiter failed with `57014` 10 ms after the first one's lock timeout. The cause isn't known; nothing in the booking cancels its statements | test-results §8, finding F-T9-2 | **Open.** 1 in 22 known runs of T8-15. It can make the PR gate fail now and then |
