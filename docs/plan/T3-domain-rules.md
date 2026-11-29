# T3 — Domain: pure scheduling rules

- **Status:** Blocked on T1 · **Depends on:** T1 (can run in parallel with T2) · **Touches:**
  `src/Keyloop.Scheduler.Domain`, `tests/Keyloop.Scheduler.Domain.Tests`
- **Design refs:** [`requirements.md`](../design/requirements.md) FR-1, FR-2, FR-4, I-3, I-5, A-1,
  A-4, A-8, A-9; [`data-model.md`](../design/data-model.md) §9, §10.4;
  [`api-contract.md`](../design/api-contract.md) §2.3, §5.2, §6;
  [`code-layout.md`](../design/code-layout.md) §3.1 (exact signatures)

## Goal and why

Every correctness rule that needs no I/O lives here, so it can be tested in milliseconds without a
database (NFR-8, `architecture.md` §2.2): the interval, opening hours across time zones and DST,
the stage-3 rule list, the deterministic pick and the request fingerprint. Persistence (T4) and
Application (T5) call these functions instead of re-implementing them.

## Scope

**In:** the types and functions in code-layout §3.1, and nothing more.

**Out:** loading data, logging, `TimeProvider`. Domain takes `now` as a parameter, and Application
supplies it.

## Implementation notes

- `ServiceInterval.From(startAt, durationMinutes)`: `StartUtc = startAt.UtcDateTime`, and
  `EndUtc = StartUtc.AddMinutes(duration)`. Both are `DateTimeKind.Utc`. Duration in UTC keeps the
  real length across DST (I-5, data-model §9).
- `Overlaps`: `a.StartUtc < b.EndUtc && b.StartUtc < a.EndUtc` (half-open, FR-2).
- `OpeningHoursRule.IsWithin`:
  - Convert both ends with `TimeZoneInfo.ConvertTimeFromUtc`.
  - Reject if `dayWindow` is null, if the local dates differ, if local start < `OpensAt`, or if
    local end > `ClosesAt`.
  - An end exactly at `ClosesAt` is accepted (data-model §9).
- `LocalIsoDayOfWeek`: `DayOfWeek.Sunday` → 7, otherwise `(int)DayOfWeek`.
- `BookingRules.Evaluate`, following contract §2.3:
  - not-found rules are always checked;
  - `VehicleNotOwnedByCustomer` only when the customer and the vehicle both exist;
  - `StartInPast` when `StartAt < now` (equal is accepted);
  - `OutsideOpeningHours` only when `DurationMinutes` and `DealershipZone` are both known.
  - The result is sorted by enum value.
- `Allocation.Pick`:
  - A bay is free if no `BusyAppointment.ServiceBayId` equals its ID. The same goes for
    technicians.
  - The vehicle is busy if any row has `VehicleId == vehicleId`. Rows from other dealerships can
    appear through the vehicle branch of statement 8; their bay and technician IDs simply match
    nothing.
  - If anything fails, return `NotAvailable` with **every** failed reason in enum order. Otherwise
    pick the first free bay and the first free technician, ordered by `string.CompareOrdinal(Code)`
    and then by `Id`.
- `RequestFingerprint.Compute`: SHA-256 (`SHA256.HashData`) over UTF-8 of
  `"keyloop-booking-v1\n{c}\n{v}\n{s}\n{d}\n{startUtc:yyyy-MM-ddTHH:mm:ssZ}"`. GUIDs use the `"D"`
  format in lower case, the date uses `CultureInfo.InvariantCulture`, and there's no trailing
  newline (contract §6).

## Workflow

```mermaid
flowchart TD
  subgraph Stage3["Stage 3: BookingRules.Evaluate (before the lock)"]
    a[refs exist?] --> b[vehicle owned? only if both exist]
    b --> c[start >= now?]
    c --> d[within opening hours? only if service type + dealership known]
  end
  subgraph UnderLock["Under the lock: Allocation.Pick (called by Persistence, T4)"]
    e[overlapping rows] --> f[free bays] & g[free qualified technicians] & h[vehicle free?]
    f & g & h --> i{all ok?}
    i -- yes --> j[lowest bay code, lowest technician code]
    i -- no --> k[NotAvailable: every failed reason]
  end
  Stage3 -- empty list --> UnderLock
```

## Acceptance criteria

1. The interval is half-open and `End = Start + duration` in UTC, including across a DST change.
   (FR-2, I-5)
2. The opening-hours rule accepts a booking starting at opening and one ending exactly at closing,
   and rejects one minute over, a closed day, and a booking crossing local midnight. (A-8,
   data-model §9, V-31)
3. DST: with a seven-day window in `Europe/London`, bookings on 2026-03-29 and 2026-10-25 are judged
   on the local clock after conversion. (R-4, V-31) **AI call:** the seed is closed on Sundays, so
   the transition days are tested with a synthetic window, not the seed.
4. `BookingRules.Evaluate` lists every checkable rule, in catalogue order, and never lists a rule it
   can't check. (contract §2.3, V-37)
5. A start equal to `now` passes; one minute before fails. (contract §2.3, V-39)
6. `Allocation.Pick` reproduces AC-1, AC-3, AC-4, AC-5 and AC-9 at rule level and reports every
   failed reason. (FR-4, data-model §10.4, V-30)
7. The fingerprint vectors of contract §6 match exactly. (V-38, NFR-3)
8. The Domain project has no package references (the T1 architecture test still passes).

## Test cases

All are `Category=Unit`, in `Domain.Tests`. D1 means `Europe/London` with a window of 08:00–18:00.

| ID | Given / When / Then | Traces to | Fails without this change because |
|---|---|---|---|
| T3-01 | `From(2027-01-11T09:00Z, 60)` → `[09:00Z, 10:00Z)`, both `Kind=Utc` | AC 1 | — (new code) |
| T3-02 | `From(2026-06-01T09:00+01:00, 60)` → `[08:00Z, 09:00Z)` | AC 1, A-9 | Offset ignored |
| T3-03 | Theory: 09–10 vs 10–11 → no overlap; 09–10 vs 09:30–10:30, 09–11 vs 10–10:30, and identical → overlap | AC 1, AC-2/3/6 | Closed-interval bug |
| T3-04 | D1 Monday, Oil Change starting 08:00 → within | AC 2 | Off-by-one at opening |
| T3-05 | D1 Monday, Brake Service 16:00–18:00 → within (ends exactly at closing) | AC 2, RF-1 | `<` instead of `<=` at closing |
| T3-06 | D1 Monday, Oil Change 17:01–18:01 → outside; Brake Service 17:00–19:00 → outside (AC-11) | AC 2, RF-1 | Only the start checked |
| T3-07 | D1 Monday 07:59 → outside | AC 2 | — |
| T3-08 | Sunday 2027-01-10, `dayWindow = null` → outside | AC 2 | Closed day accepted |
| T3-09 | Window 08:00–23:59, booking 23:30 + 60 min → outside (different local dates) | AC 2 | Midnight crossing accepted |
| T3-10 | Spring DST, 7-day window: 2026-03-29T08:00Z (09:00 BST) → within; 2026-03-30T07:00Z (08:00 BST) → within; 2026-03-30T06:59Z (07:59 BST) → outside; 2026-03-28T08:00Z (08:00 GMT) → within | AC 3 | UTC used as local time |
| T3-11 | Autumn DST: 2026-10-25T00:30Z + 120 min → `EndUtc = 02:30Z` (real 2 h); with window 00:00–23:00 → within. 2026-10-24T07:00Z (08:00 BST) → within | AC 1, 3 | Local-time arithmetic |
| T3-12 | `LocalIsoDayOfWeek`: 2027-01-10T12:00Z → 7; 2027-01-11T12:00Z → 1; 2026-03-28T23:30Z (Sat 23:30 GMT) → 6; 2026-06-06T23:30Z (Sun 00:30 BST) → 7 | AC 2 | Day taken from UTC date |
| T3-13 | `Evaluate` with now = start → no `StartInPast`; start = now − 1 min → `StartInPast`; now = 06:00:30Z, start 06:00Z → `StartInPast` | AC 5 | `<=` used |
| T3-14 | Fingerprint vectors 1–3 from contract §6 (hex equality; vector 2 uses IDs parsed from upper-case strings); `From` gives equal intervals for `+01:00` and `Z` | AC 7, RF-2 | Layout or casing drift |
| T3-15 | `Evaluate`, everything valid → empty list | AC 4 | — |
| T3-16 | Unknown service type + start in past → `[ServiceTypeNotFound, StartInPast]`, no `OutsideOpeningHours` | AC 4, V-37 | Unknown duration treated as 0 |
| T3-17 | Customer unknown, vehicle exists → `[CustomerNotFound]` only; both exist, not owned → `[VehicleNotOwnedByCustomer]` | AC 4 | Ownership checked without both |
| T3-18 | Unknown dealership + outside hours → `[DealershipNotFound]` only | AC 4 | Opening hours checked without a zone |
| T3-19 | Every rule fails → list in enum order | AC 4 | Unsorted output |
| T3-20 | Pick: no busy rows, bays B1/B2, techs T1/T2/T3 → B1, T1 (AC-1) | AC 6 | — |
| T3-21 | Busy {B1,T1,Vx} → B2, T2 (AC-3) | AC 6 | Not filtering busy |
| T3-22 | Busy {B1,T1}, {B2,T2}; T3 free → `NotAvailable[NoBayAvailable]` (AC-4) | AC 6 | Reason missing |
| T3-23 | Brake Service: techs [T1]; busy {B1,T1} → `[NoQualifiedTechnicianAvailable]` (AC-5, B2 free) | AC 6 | — |
| T3-24 | Busy row with the request's vehicle (bay and technician from D2) → `[VehicleAlreadyBooked]`; D1 bays not blocked | AC 6, AC-9 | Other-dealership rows block bays |
| T3-25 | No free bay, no free technician, vehicle busy → all three, in enum order | AC 6, FR-4 | Stops at first failure |
| T3-26 | Bays `B10`, `B2` → `B10` (ordinal); equal codes → lower `Id` | AC 6, data-model §10.4 | Culture-aware compare |
| T3-27 | Empty bay list → `[NoBayAvailable]` | AC 6 | Exception on empty list |
| T3-28 | `ReasonCodes.ToCode` theory: every `BookingRuleCode` and `AvailabilityReason` → the exact contract §5.2 string (e.g. `VehicleNotOwnedByCustomer` → `VEHICLE_NOT_OWNED_BY_CUSTOMER`) | contract §5.2 | Codes spelled in several places |

## Steps

- [ ] Write T3-01 to T3-03 and run them: they fail (types missing). Implement `ServiceInterval`, then run: pass.
- [ ] Write T3-04 to T3-12, run (fail), implement `OpeningHours` and `OpeningHoursRule`, run (pass).
- [ ] Write T3-13 and T3-15 to T3-19, run (fail), implement `BookingRuleCode`, `BookingRuleInputs` and `BookingRules`, run (pass).
- [ ] Write T3-20 to T3-27, run (fail), implement `Resource`, `BusyAppointment`, `AvailabilityReason`, `AllocationResult` and `Allocation`, run (pass).
- [ ] Write T3-14, run (fail), implement `RequestFingerprint`, run (pass).
- [ ] Write T3-28, run (fail), implement `ReasonCodes`, run (pass).
- [ ] Remove the T1 `AssemblyMarker` and point the architecture test at `ServiceInterval`.
- [ ] Run `VERIFY_SKIP_INTEGRATION=1 scripts/verify.sh`: exit 0.
- [ ] Commit: `USC: T3 domain scheduling rules`.

## How to test

```bash
dotnet test tests/Keyloop.Scheduler.Domain.Tests              # no Docker needed
dotnet test tests/Keyloop.Scheduler.Domain.Tests -- --filter-trait "Category=Unit"
```

Expected: all T3 tests pass in well under a second each.

Manual check (mutation): change the closing comparison from `<=` to `<`, and T3-05 fails. Remove
`VehicleAlreadyBooked` from the reasons, and T3-24/T3-25 fail. Revert both.

## Definition of done

- [ ] AC 1–8 hold; T3-01 to T3-28 pass.
- [ ] `project-code-review` in a fresh subagent (diff + requirements FR-1/2/4 + data-model §9–10 + contract §2.3, §6) → no blocking findings.
- [ ] AGENTS.md §8 report.
