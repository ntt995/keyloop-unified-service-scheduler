# Capacity Estimation — The Unified Service Scheduler

- **Status:** Approved (2026-11-28). Amended 2026-12-02: C-11 and C-18 statuses settled by the
  human after T9 verification; the estimates themselves are unchanged. Amended
  2026-12-03 (human-approved): C-13 set to 6 months and confirmed, because the horizon is now a
  booking rule; the hot set in §2.5 recomputed
- **Date:** 2026-11-28
- **Depends on:** [`requirements.md`](requirements.md) (approved)

A back-of-envelope estimate of load and storage, to find out what the requirements actually
justify. It is technology-neutral. Figures are rounded, and the arithmetic was computed by script
(see Verification).

---

## 1. Inputs

The brief gives **no** scale figures, so every input is an assumption (`C-n`) until confirmed.
They describe a plausible *design target*: a national dealer network, sized deliberately larger
than the assessment demo.

| ID | Input | Value | Basis | Status |
|---|---|---|---|---|
| C-1 | Dealerships on the platform | 1,000 | National dealer network for one market | open |
| C-2 | Service bays per dealership | 10 | Mid-size service department | open |
| C-3 | Technicians per dealership | 12 | Slightly more technicians than bays | open |
| C-4 | Opening hours | 10 h/day (e.g. 08:00–18:00), 6 days/week | Consistent with A-8 | open |
| C-5 | Average service duration | 1.5 h | Mix of short (oil change) and long (brake) jobs | open |
| C-6 | Bay utilisation | 75 % | Typical busy service department | open |
| C-7 | Booking attempts per confirmed appointment | 1.5 | Some requests are rejected and retried at another time | open |
| C-8 | Reads (fetch by ID) per appointment | 3 | Confirmation, staff lookup, day-of check | open |
| C-9 | Traffic window | Business hours only (10 h/day) | Conservative: concentrates all traffic, ignores time-zone spread | open |
| C-10 | Peak-to-average factor | 5× | e.g. Monday-morning rush | open |
| C-11 | Stored size per appointment, including indexes | 1 KB | ~250 B raw fields (7 IDs, 2 timestamps, status, idempotency key, audit times) × ~2 for indexes, rounded up | confirmed (human, 2026-12-02; test-results §9: 870 bytes per row measured, T9-04) |
| C-12 | Appointment retention | 3 years | Set by the human (2026-11-28), replacing the original 7-year proposal | confirmed |
| C-13 | Booking horizon (how far ahead people book) | 6 months (originally 30 days) | Set by the human (2026-12-03), and enforced by FR-1 as requirements A-12 | confirmed (human decision 2026-12-03). The hot set below is now an upper bound: it assumes every day up to the horizon is booked to C-6 utilisation |
| C-14 | Active customers per dealership; vehicles per customer | 2,000; 1.2 | Size of reference data (seeded per A-10) | open |
| C-15 | Idempotency-key retention | 24 h | Long enough to cover client retries | rejected (2026-11-28): keys are stored only with confirmed appointments and kept as long as the appointment (architecture Q-1, Option A); their size is already in C-11 |
| C-16 | Burst size: simultaneous booking requests for the same slot at one dealership | 50 | Set by the human (2026-11-28). E.g. customers booking online during a promotion, or the start-of-day rush | confirmed |
| C-17 | Booking attempts per confirmed appointment on a nearly full day | 10 | Worst case for C-7: people keep trying nearby times until one succeeds | open |
| C-18 | Time for one booking's check and write, while it holds its turn | 5–20 ms (10 ms central) | Typical for a short transaction touching a few dozen rows. Not measured at design time; measured by T8's burst tests (status) | confirmed as a conservative capacity-planning estimate under the tested conditions, not as a guaranteed upper bound (human decision 2026-12-02, T9; evidence in [`test-results.md`](../verification/test-results.md) §9: 0.6–3.8 ms per turn in Release, 10.7–11.9 ms in the slowest Debug burst). The estimate stays 5–20 ms |

## 2. Derived figures

### 2.1 Appointments per day
- Bay capacity = opening hours ÷ duration = 10 h ÷ 1.5 h ≈ **6.7 jobs/bay/day**.
- Per dealership = 10 bays × 6.7 × 75 % = **50 appointments/day**.
- Platform = 1,000 × 50 = **50,000 confirmed appointments/day**.

### 2.2 Request rates
| Flow | Per day | Average RPS (÷ 36,000 s window) | Peak RPS (× 5) |
|---|---|---|---|
| Booking attempts (writes) | 50,000 × 1.5 = 75,000 | 2.1 | **~10** |
| Fetch by ID (reads) | 50,000 × 3 = 150,000 | 4.2 | **~21** |
| **Total** | 225,000 | 6.3 | **~31** |

Read-to-write ratio ≈ **2 : 1**. Booking is write-heavy compared with typical web traffic.

### 2.3 Contention (the number that matters for NFR-1)
Concurrency conflicts only happen **within one dealership**, because bays, technicians, and
vehicles never cross dealerships (I-4).

- Booking attempts per dealership at peak = 75 ÷ 36,000 s × 5 ≈ **0.01 per second ≈ 38 per hour**,
  or about one every 1.5 minutes.

So simultaneous requests for the same dealership are **rare, but not impossible**: two advisors,
or an advisor and a customer, booking at the same moment (AC-7). Correctness still needs a
deliberate mechanism. The average rate alone rules out no mechanism, including making all
bookings within one dealership take turns. Whether that holds up depends on the time per turn
(C-18), estimated below; T8 later measured it (C-18's status, and
[test-results §9](../verification/test-results.md#9-status-of-the-open-assumptions-t9-ac-8)).

**Bursts on one slot (C-16 to C-18).** The average above hides bursts. There is no separate
"check" call: FR-2's check and FR-3's write are one atomic step, so every check *is* a booking
attempt, and only one request can win the last bay and technician.

- **Throughput is still not the problem.** On a nearly full day (C-17 = 10 attempts per success),
  the platform peak rises to ~69 writes/s, and one dealership to ~250 attempts/hour.
- **Waiting time is.** To keep exactly one winner, competing requests for one dealership must
  take turns somewhere. With T ms per turn (C-18), the k-th of 50 simultaneous requests waits
  about k × T:

  | T (C-18) | 95th of 50 requests (≈ 48th in line) | Last of 50 |
  |---|---|---|
  | 5 ms | ~240 ms | ~250 ms |
  | 10 ms | ~480 ms | ~500 ms |
  | 20 ms | ~960 ms | ~1 s |

  At 10 ms or more, the requests in a 50-request burst reach the 500 ms booking target (NFR-4).
  The overall p95 across the day is barely affected because bursts are rare, but the people in
  the burst feel it.
- **Retries can multiply the work.** If a mechanism detects conflicts at a coarse level (for
  example, any change at the dealership) and the losers retry, each round confirms one request
  and the rest go again: up to 50 × 51 ÷ 2 = **1,275 checks** for one burst of 50. Detecting
  conflicts per bay and technician, or taking turns without retrying, keeps it near 50.
- **Losers should be rejected promptly.** Once the last bay or technician is taken, the remaining
  requests should get `NO_BAY_AVAILABLE` or `NO_QUALIFIED_TECHNICIAN_AVAILABLE` on their next
  check, not wait or retry further.

This burst, not average load, is the scenario that separates the candidate concurrency mechanisms
in Phase 2/3. It is tested by AC-7 (50 simultaneous requests).

### 2.4 Cost of one availability check
Each check only looks at **one dealership's appointments that overlap one interval**: at most
about 50 appointments a day, 10 bays, and 12 technicians. The work per request is tiny and
doesn't grow with the number of dealerships.

### 2.5 Storage
| Data | Calculation | Size |
|---|---|---|
| Appointments per year | 50,000 × 312 operating days = 15.6 M records × 1 KB | **~16 GB/year** |
| Appointments, 3-year retention | 16 GB × 3 | **~48 GB** |
| Hot set (bookable horizon) | 50,000 × ~156 operating days in 6 months = 7.8 M × 1 KB. An upper bound: it assumes the whole horizon is booked to 75 % (with 30 days it was 1.3 M, ~1.3 GB) | **≤ ~7.8 GB** |
| Reference data | 2 M customers + 2.4 M vehicles + bays, technicians, qualifications ≈ 4.5 M rows × ~500 B | **~2.2 GB** |
| Idempotency keys | Stored on the confirmed appointment row; included in C-11's 1 KB | **no separate store** |

The hot working set (future appointments plus reference data) is at most about **10 GB**
(it was 3.5 GB with a 30-day horizon). That still fits one datastore node. Whether it all stays in
memory depends on the server's RAM, which this estimate doesn't size. Each availability check reads
only one dealership's appointments overlapping one interval (§2.4), so the check's cost doesn't grow
with the horizon. The volume test was sized for the 30-day hot set (1.3 M rows, `test-results.md` §8) and wasn't
repeated at 7.8 M: known limitation L-17.

### 2.6 Bandwidth
About 31 peak RPS × ~2 KB (request + response) ≈ **64 KB/s ≈ 0.5 Mbit/s**. Negligible.

## 3. Sanity check

- **~10 booking attempts/s and ~21 reads/s at peak.** These are *demand* figures only. This
  document does **not** estimate datastore capacity, and no headroom figure is claimed. Capacity
  depends on things that don't exist until Phase 3 and can only be measured after that: how
  many statements each request runs, the cost of the availability query, the indexes, I/O, and
  time spent waiting for locks or turns. A rate × time product (e.g. requests/s × elapsed time)
  gives the average number of requests in progress or waiting. It does not give the number of
  CPU cores needed.
- **~48 GB over three years** fits comfortably on a single node's disk.
- The demo build for the assessment will run with a handful of seeded dealerships, far below
  even these figures.

**Conclusion of the sanity check:** nothing in the demand figures *requires* more than **one
application instance and one datastore**. That one datastore is enough is a **hypothesis**, to
be confirmed by a load test in Phase 4, not a computed result.

## 4. Sensitivity

Which assumption, if wrong by 10×, would change the architecture?

| Change | Effect | Changes the architecture? |
|---|---|---|
| Dealerships × 10 (10,000; multi-market) | ~100 writes/s and ~310 total RPS at peak; ~160 GB/year, ~480 GB over 3 years | **Not expected** for throughput, but unverified until a load test measures datastore capacity. **No** for storage: ~480 GB still fits on one node. Archival or time-partitioning only if history nears ~1 TB |
| Per-dealership demand × 10 (mega-site or promotion spike) | ~0.1 attempts/s per dealership | **Not expected** on average, if a turn takes about 10 ms (C-18). Bursts are the real test (§2.3) |
| Retention × 10 (30 years) or record size × 10 | ~480 GB | **No**, as above. The hot set is unaffected by retention |
| **"Browse availability" added** (future work: suggest times, show open slots) | If users search about 20 times per booking: ~140 RPS peak at 1,000 dealerships, ~1,400 RPS at 10,000 | **Yes, potentially.** This read path is the first thing that could justify read-optimised availability data or caching |
| Peak factor 5× → 50× | ~100 writes/s, ~310 RPS total | **Not expected**; same caveat as the ×10 dealerships row |
| Multi-region or high-availability requirement | Not a capacity question | **Yes**, but driven by availability needs, not load. Currently NFR-5 accepts a single instance |

## 5. Conclusion

**What the numbers justify:**
- Starting with one stateless application instance and one transactional datastore. Demand
  doesn't call for more; datastore capacity is still to be confirmed by a load test (§3). NFR-5's
  "could scale out" stays a design property, not a deployment need.
- The deciding factor is **correctness under concurrency (NFR-1), not scale.** Contention is
  per dealership and low, so a simple, strongly consistent mechanism is affordable. The choice of
  mechanism belongs to Phase 2/3 and an ADR.
- NFR-4 latency targets (booking p95 < 500 ms, read p95 < 300 ms) are plausible under normal
  load if each request touches a few dozen rows through suitable indexes. That is a design goal
  for Phase 3, not a result, until it is measured. The hardest case is a
  50-request burst on one slot (§2.3): it stays within target only if each turn takes well
  under 10 ms (C-18), so the concurrency mechanism must keep that step short and avoid retry
  loops. No change to NFR-4 is proposed.

**What the numbers do *not* justify, now:**
- Caching, read replicas, sharding or partitioning, message queues or asynchronous booking,
  multiple services, or multi-region deployment.

**Revisit when:**
- Availability browsing or "suggest times" is added (see §4).
- The appointment history approaches about 1 TB.
- A high-availability or multi-region requirement appears.
- A load test shows a turn takes more than about 10 ms (C-18), or real bursts exceed 50 (C-16).

---

### Assumptions
C-1 to C-18 (§1). None comes from the brief. C-12 (3-year retention) and C-16 (burst of 50) are
confirmed by the human; C-11 and C-18 were confirmed by the human on 2026-12-02 from T8 and T9
measurements (C-18 as a conservative planning estimate, not a guaranteed upper bound); the rest
are open.

### Risks
- **R-5 Scale assumptions and datastore capacity unvalidated.** The real network size is
  unknown, and datastore capacity has not been estimated or measured (§3). Mitigation: §4
  suggests that 10× on any input except future availability browsing (out of scope) does not
  change the topology. A Phase 4 load test at the peak rates and the 50-request burst confirms
  or refutes this.
- **R-6 Storage growth over the retention period.** Low impact within the design target (~48 GB).
  Keeping only 3 years means appointments older than that must eventually be removed or archived;
  how is a later decision, not built now.
- **R-2 (from requirements) is reinforced.** Contention is rare, which makes double-booking bugs
  hard to spot in manual testing. Detection must rely on a deliberate concurrency test (AC-7),
  not on observed incidents.
- **R-7 Latency during a burst on one slot.** Medium likelihood (promotions, start-of-day rush),
  medium impact: requests at the back of a 50-request burst can exceed the 500 ms booking target
  if a turn takes 10 ms or more, and retry loops can multiply the work up to ~1,275 checks.
  Mitigation: weigh this explicitly in the concurrency ADR (Phase 2/3), and measure it with AC-7
  (50 simultaneous requests).

### Verification
- Ran every calculation with a script (`python3 -I`, run inline on 2026-11-28). Results matched
  the figures above: 6.67 jobs/bay/day; 50,000 appointments/day; write peak 10.4 RPS, read peak
  20.8 RPS, total peak 31.2 RPS; per-dealership peak 0.0104 attempts/s (37.5/h); 15.6 M
  appointments/year → 16.0 GB/year, 47.9 GB over 3 years (1 KB = 1,024 B); hot set 1.29 M
  records ≈ 1.32 GB;
  reference data 4.48 M rows ≈ 2.24 GB; idempotency keys 7.5 MB (since removed: C-15 rejected); peak bandwidth 64 KB/s
  (0.51 Mbit/s); ×10 dealerships → 104 write RPS, 312 total RPS, 479 GB over 3 years;
  browse scenario 139 RPS (1,389 RPS at ×10); C-17 = 10 → 69.4 write RPS at peak, 250
  attempts/hour per dealership; burst of 50 → k-th waits k × T, 48th (p95) 240 / 480 / 960 ms and
  last 250 / 500 / 1,000 ms for T = 5 / 10 / 20 ms; coarse-grained retry rounds 50 × 51 ÷ 2 =
  1,275 checks.
- Checked that units are consistent throughout (records, bytes, seconds).
- Checked that no technology, product, or vendor is named.
- **Not verified:** whether the inputs C-1 to C-18 reflect a real customer. They need human
  confirmation. C-18 (time per turn) is an estimate, not a measurement; a load test in Phase 4
  should measure it.
- **Not verified:** datastore capacity and headroom. They are deliberately not estimated here
  (§3), because they depend on queries, indexes, I/O and lock waits defined in Phase 3. Verify
  with a load test at peak rates (§2.2) and the 50-request burst (AC-7).
