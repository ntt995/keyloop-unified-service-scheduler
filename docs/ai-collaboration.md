# AI Collaboration Log

A running record of how AI was used on this project: significant prompts and recommendations,
human decisions, AI suggestions that were rejected or corrected, how work was verified (with
actual results), and lessons learned.

**Update rule:** append an entry when a significant decision, correction, or verification
happens, not at the end of the project. Entries are chronological and are never rewritten.
Corrections go in a new entry that references the old one.

---

## Decision log

| Date | Phase | Decision | Decided by | Reference |
|------|-------|----------|------------|-----------|
| 2026-11-28 | 0 | Prefix project skills (`project-system-design`, `project-code-review`) instead of the exact names `system-design` / `code-review` | Human (AI recommended) | [Entry 1](#entry-1--phase-0-ai-engineering-setup) |
| 2026-11-28 | 0 | Store the assessment brief verbatim in `docs/assessment-brief.md`, with a scope summary in `AGENTS.md` | Human | Entry 1 |
| 2026-11-28 | 0 | No project-scoped MCP servers in Phase 0; document candidates in `docs/tooling.md` | AI proposal, approved in plan | Entry 1 |
| 2026-11-28 | 0 | Phase 0 setup approved (with the Phase 1 plan) | Human | Entry 2 |
| 2026-11-28 | 1 | Both customer self-service and dealership staff can book; no roles, authorization, or authentication for now | Human | [Entry 2](#entry-2--phase-1-requirements-analysis) |
| 2026-11-28 | 1 | API only, no UI | Human (AI recommended) | Entry 2 |
| 2026-11-28 | 1 | Unavailable slot → reject with reason; no alternative-time suggestions | Human (AI recommended) | Entry 2 |
| 2026-11-28 | 1 | Cancellation and rescheduling out of scope, documented as future work | Human | Entry 2 |
| 2026-11-28 | 1 | Drop the "owner" field from assumptions (single decider); AGENTS.md §5/§8 and `project-system-design` updated | Human (correction) | Entry 2 |
| 2026-11-28 | 1 | Requirements doc approved; all assumptions A-1 to A-11 confirmed | Human | Entry 3 |
| 2026-11-28 | 1 | Appointment retention 3 years (C-12), replacing the proposed 7 years | Human | [Entry 3](#entry-3--phase-1-capacity-estimation) |
| 2026-11-28 | 1 | Burst size of 50 simultaneous requests per slot (C-16); AC-7 extended to 50 requests | Human (AI proposed) | Entry 3 |
| 2026-11-28 | 1 | Remove unverified datastore headroom claims from the capacity estimate | Human (correction) | Entry 3 |
| 2026-11-28 | 1 | Capacity estimate approved; move to Phase 2 (architecture) | Human | Entry 3 |
| 2026-11-28 | 2 | Stated preference for C#/.NET 10 as the application stack (input to ADR 0002, not yet its acceptance) | Human (AI recommended) | [Entry 4](#entry-4--phase-2-architecture) |
| 2026-11-28 | 2 | Q-1 resolved, Option A: store the idempotency key only with confirmed appointments; re-evaluate retried rejections. NFR-3 reworded, AC-13 added, C-15 rejected | Human (AI recommended) | Entry 4 |
| 2026-11-28 | 2 | HLD (`architecture.md`) approved, after the human's own corrections | Human | Entry 4 |
| 2026-11-28 | 2 | ADR 0001 accepted: one deployable (modular monolith) plus one datastore | Human | Entry 4 |
| 2026-11-28 | 2 | ADR 0002 accepted: C# on .NET 10 LTS with ASP.NET Core | Human | Entry 4 |
| 2026-11-28 | 2 | ADR 0003 accepted: HTTP/JSON API, required Idempotency-Key, Problem Details | Human | Entry 4 |
| 2026-11-28 | 2 | ADR 0004 accepted: PostgreSQL 18 | Human | Entry 4 |
| 2026-11-28 | 2 | ADR 0005 accepted: per-dealership lock plus exclusion constraints, with the lock protocol | Human | Entry 4 |
| 2026-11-28 | 2 | ADR 0006 accepted: container images and Docker Compose | Human | Entry 4 |
| 2026-11-28 | 2 | Phase 2 complete; move to Phase 3 (detailed design), starting with the data-access library ADR | Human (AI recommended order) | Entry 5 |
| 2026-11-28 | 3 | Data access: Dapper + DbUp over Npgsql, not EF Core (ADR 0007 drafted as Proposed) | Human (AI recommended EF Core) | Entry 5 |
| 2026-11-28 | 3 | Migrations run by a one-shot Compose job, not at app startup | Human (AI recommended startup) | Entry 5 |
| 2026-11-28 | 3 | Double violation (key + vehicle): key-reuse error wins; ADR 0005's mapping narrowed inside ADR 0007 (no superseding ADR); `architecture.md` §3.2 amended | Human (raised the issue; AI recommended recording it this way) | Entry 5 |
| 2026-11-28 | 3 | Lock timeout mandatory in ADR 0007 (rule 2a): required config, transaction-scoped, less than Command and HTTP timeouts; pool sized with it in the concurrency step | Human (raised the issue) | Entry 5 |
| 2026-11-28 | 3 | Lock timeout applied with `SET LOCAL` (not `set_config`); `55P03` → retryable busy response with explicit rollback and connection release; contention/timeout integration test | Human | Entry 5 |
| 2026-11-28 | 3 | ADR 0007 accepted: Dapper over Npgsql 10.0.4, DbUp migrations in a one-shot Compose job, separate DB roles | Human | Entry 5 |

---

## Entries

### Entry 1 — Phase 0: AI engineering setup
**Date:** 2026-11-28 · **Agent:** Claude Code (Claude Opus 5.5) · **Mode:** plan mode, then implementation

**Prompt / request (summary):** Set up a controlled AI-assisted engineering environment before
requirements work. Create `AGENTS.md`, a `CLAUDE.md` pointer, two initial skills (system design,
code review), an MCP and tooling assessment, and this log. Don't define framework-specific or
database-specific rules yet. Don't start Phase 1 without approval.

**Context found:** empty directory, only `.claude/settings.json` (Superpowers plugin), not a git
repo, no challenge brief in the repo.

**AI recommendations:**
1. Ask for the assessment brief instead of writing scope from guesswork.
2. Rename the skills with a `project-` prefix. Claude Code already has a built-in `/code-review`
   and a plugin skill `engineering:system-design`, so the exact names could shadow those skills
   or be shadowed by them.
3. Make `CLAUDE.md` a pure `@AGENTS.md` import plus Claude-only notes, to avoid duplicated rules.
4. Don't add a project `.mcp.json`. Microsoft Learn MCP (read-only, no credentials) is already
   available at user level for later .NET verification.
5. Run `git init` with no commit until asked.

**Human decisions:**
- Supplied the brief (The Unified Service Scheduler).
- Accepted the `project-` prefix (recommendation 2).
- Approved the overall Phase 0 plan.

**Rejected or corrected AI suggestions:** none so far.

**Self-corrections by AI:** removed a .NET-specific `.gitignore` entry (`appsettings.*.local.json`)
from the first draft. It was framework-specific and conflicted with the "no premature stack rules"
constraint.

**Verification:** see the Phase 0 verification results below (commands and actual output).

**Lessons learned:**
- Check skill names against built-in and plugin skills before creating them.
- Gaps in the brief (UI vs. API, auth, time zones, scale, how "qualified" is defined, and so on)
  are recorded in `AGENTS.md` §1 as Phase 1 questions, so later agents don't assume answers.

#### Phase 0 verification results
All checks were run on 2026-11-28 after the files were created.

| Check | Command (summary) | Actual result |
|-------|-------------------|---------------|
| Expected files present | `find . -type f` (excluding `.git`) | 12 files, matching the planned structure |
| Secrets ignored | `git check-ignore` on `.env`, `.env.local`, `.claude/settings.local.json`, `secret.key` | All 4 ignored. `.env.example` is not ignored, as intended |
| No secrets committed | `grep -rniE` for key/secret/token/password assignments | No matches |
| Skill frontmatter valid | `head` of each `SKILL.md` | `name: project-code-review`, `name: project-system-design` |
| Skills discovered by Claude Code | fresh headless session: `claude -p "...list skills starting with project-..."` with no tools allowed | `project-code-review, project-system-design` |
| `CLAUDE.md` → `AGENTS.md` import works | same session, asked to quote the §4 heading from context with no file tools | `## 4. Restrictions against unapproved architectural changes` (exact match) |

**Not verified:** how well the skills work in practice (whether the review catches real defects,
whether the design workflow produces approvable docs). This can only be judged in Phases 1 and 4.
Revisit then.

---

### Entry 2 — Phase 1: requirements analysis
**Date:** 2026-11-28 · **Agent:** Claude Code (Claude Opus 5.5) · **Skill:** `project-system-design` (step 1) · **Mode:** plan mode, then writing

**Prompt / request:** "analyze the requirement on @docs/assessment-brief.md"

**AI recommendations:**
1. Break each phrase of the brief down into what it implies (e.g. "for the entire service
   duration" → interval check; "before confirming" → check and write must be atomic).
2. Write 5 FRs, 8 NFRs, 7 invariants, 10 assumptions, and 12 acceptance examples.
3. Ask the four questions that change scope most: who books, delivery surface, behaviour when
   no slot is available, and cancellation. Recommended API only, reject with reason, and
   cancellation out of scope.

**Human decisions:** see the Decision log rows for Phase 1. Notable: the human chose a
broader actor assumption than any option offered (both customer and staff book, no auth).

**Rejected or corrected AI suggestions:**
- The human rejected the plan's labelling of each assumption as AI- or human-owned: "do not need
  to state which is ai and which is human because you only asked me one". The labels were
  removed from the doc, and the owner requirement was removed from `AGENTS.md` §5/§8 and the
  `project-system-design` skill.

**Self-corrections by AI:** the first draft had a `NO_COMBINED_AVAILABILITY` rejection reason,
and AC-6 expected it. On review this was impossible: under A-2, bays and technicians are
independent, so a free bay and a free qualified technician can always be paired. The reason code
was removed, FR-4 now lists every failed constraint, and AC-6 was rewritten to test the "entire
duration" rule properly (a bay free at the start time but not for the whole job). A third
technician was added to the example setup so AC-4 and AC-6 are unambiguous.

**Verification:** manual traceability checks only. This is a design step, so there's no code to
run. Each FR traced to the brief or an assumption; each acceptance example traced to an
FR/NFR/invariant (the "Covers" column); the examples re-walked by hand against the setup
(this found the AC-6 issue above); confirmed no technology is named.

**Lessons learned:**
- Walking each acceptance example step by step against a concrete setup catches logic errors that
  reading the FRs alone misses. Keep doing it for design docs.
- When the human's answer doesn't match any offered option, record their words, not the nearest
  option.

---

### Entry 3 — Phase 1: capacity estimation
**Date:** 2026-11-28 · **Agent:** Claude Code (Claude Opus 5.5) · **Skill:** `project-system-design` (step 2)

**Prompt / request:** "Approved, proceed to capacity estimation"

**Human decisions before this step:** approved `requirements.md`, and confirmed all assumptions
A-1 to A-11 by editing the doc directly.

**AI recommendations** (in [`docs/design/capacity.md`](design/capacity.md)):
1. The brief has no scale figures, so I proposed a design target (C-1 to C-15): 1,000
   dealerships, each with 10 bays, 12 technicians, and about 50 appointments a day.
2. Result: ~31 RPS at peak (10 writes, 21 reads), ~110 GB over 7 years, and a hot set of ~3.5 GB.
   (Retention later changed to 3 years, giving ~48 GB; see the correction below.)
   One application instance and one transactional datastore are enough, with about 100× headroom.
3. Key insight: contention is per dealership and low (~38 attempts/hour at peak). So the hard
   problem is correctness (NFR-1), not throughput. A simple, strongly consistent mechanism is
   affordable, and the choice of mechanism is deferred to an ADR.
4. Sensitivity: only a future "browse availability / suggest times" feature could justify
   caching or read-optimised data. Everything else survives 10×.
5. Explicitly not justified now: caching, replicas, sharding, queues, multiple services,
   multi-region.

**Rejected or corrected AI suggestions:**
- Human asked to change C-12 from 7 years to 3 years of retention. The AI misread the first
  message ("make calculation for 3gb instead of 7 years") as a 3 GB storage budget and reworked
  the doc around it. The human then clarified "I means 3 years", and the 3 GB version was
  replaced. Result: ~48 GB over 3 years (×10 dealerships: ~480 GB). The ×10 sensitivity rows
  change from "Maybe" to "No" for storage, because ~480 GB still fits on one node. C-12 is now
  `confirmed`.
- Lesson: when a short instruction has a likely typo and the two readings lead to very
  different work, ask before editing.
- Human asked whether many requests could compete for one slot before a booking succeeds. The
  AI agreed the estimate only used averages and had missed this. It proposed a "hot slot"
  analysis and extending AC-7 from 2 to N simultaneous requests. **Human decision (2026-11-28):**
  approved both, with a burst size of 50 (C-16, confirmed). Added C-17 (10 attempts per success
  on a nearly full day) and C-18 (5–20 ms per turn, not measured), both open. Findings: throughput
  is still fine (~69 writes/s at peak), but in a 50-request burst the requests at the back wait
  ~480–500 ms if a turn takes 10 ms, and coarse conflict detection with retries can cost up to
  1,275 checks. Added R-7. AC-7 in `requirements.md` (already approved) now uses 50 requests and
  records burst latency against NFR-4; the human approved this change.
- Lesson: per-dealership averages hide bursts. For contention, size the worst moment, not just the
  average.
- Human review comment (in Vietnamese): consider removing the "primary has more than 10×
  headroom" conclusion. Datastore capacity depends on the availability query, indexes, I/O and
  lock waits, and a rate × elapsed-time product gives requests in progress, not CPU cores. The
  quoted figures (560 statements/s, 1,100 queries/s) were not in this repo's docs, but
  `capacity.md` made the same kind of claim ("~100× headroom", "10³ writes/s typical", "large
  headroom"). **Corrected:** removed every headroom claim. §3 now gives demand only and calls
  the single datastore a hypothesis for a Phase 4 load test. §4 "No" became "Not expected"
  for throughput. §5, R-5 and Verification were updated.
- Lesson: don't compare demand to a remembered "typical server" figure and call the result
  headroom. State demand, list what capacity depends on, and leave the headroom figure to a
  measurement.

**Verification:** all arithmetic computed by an inline `python3 -I` script, not by hand; the
figures are listed in the doc's Verification section. Units checked. No technology named.
Not verified: whether the C-inputs match a real network, which needs human confirmation.

**Lessons learned:**
- Doing the per-dealership contention calculation (§2.3) was more useful for the design than the
  platform-wide RPS. It shows *where* the hard problem is.

---

### Entry 4 — Phase 2: architecture
**Date:** 2026-11-28 · **Agent:** Claude Code (Claude Opus 5.5) · **Skill:** `project-system-design` (steps 3–4)

**Prompt / request:** "approved, proceed to phase 2"

**Question asked first:** application stack preference, because it changes the datastore and
concurrency options. Human answer: C#/.NET 10 (the AI's recommendation, based on the installed
SDK and the Microsoft Learn MCP).

**AI recommendations** (all `Proposed`, see [`docs/design/architecture.md`](design/architecture.md)):
1. ADR 0001: one stateless deployable (modular monolith) plus one datastore. The check and the
   insert stay in one local transaction.
2. ADR 0002: C# on .NET 10 LTS with ASP.NET Core, not .NET 11 STS (same end of support, less
   mature).
3. ADR 0003: HTTP/JSON API, required `Idempotency-Key` header, Problem Details errors.
4. ADR 0004: PostgreSQL 18. It is the only option where the datastore enforces no overlap itself
   (exclusion constraints). Not 19, which was released nine days earlier.
5. ADR 0005: per-dealership lock at the start of the booking transaction, with exclusion
   constraints as a backstop. Key reasoning: the deterministic pick (A-4) makes every request in a
   burst aim at the same bay, so optimistic schemes would turn the 50-request burst into retry
   storms. The constraint also covers the one case the lock misses: the same vehicle booked at two
   dealerships at once.
6. ADR 0006: Docker Compose for the one-command local run, not native processes or .NET Aspire.
7. Open questions: Q-1 (should a retry of a rejected request replay the rejection, or
   re-evaluate? The recommendation changes NFR-3 wording) and Q-2 (pick rule).

**Rejected or corrected AI suggestions:**
- Review comment, High (shared by the human): ADR 0005 never said *when* a waiting request sees
  the winner's booking. It needs Read Committed, the lock in its own statement, and the
  idempotency and availability reads afterwards. A lock combined with the lookup reads a snapshot
  from before the wait, and then even code that took the lock hits a bay `23P01`. That
  contradicted the ADR's claim that such an error means the lock was bypassed. The AI agreed
  after checking the PostgreSQL isolation docs (§13.2.1–13.2.2, via a subagent), and added one
  more case: under Repeatable Read the same stale read happens silently, because the winner only
  locks the dealership row and never updates it. **Human decision:** apply. **Corrected:** ADR 0005
  now has a "lock protocol" section (explicit Read Committed; lock as a separate statement; reads
  after it; reference reads may come before), a reworded diagnosis for bay or technician `23P01`, a
  new accepted downside, follow-ups for the data-access ADR and a code-review check, and a
  deterministic two-transaction test. `architecture.md` §3.1 links the step order to the
  protocol, and §3.2 has a row for a bay or technician `23P01`.
- Lesson: a locking design isn't complete until it says what each statement can *see* after the
  wait, not just who waits. State the isolation level and the statement order as part of the
  decision.
- Review comment, High (shared by the human): a successful booking retried after its start time
  would fail "start in the past", because the time-sensitive rules ran before the key lookup. A
  key reused at two dealerships was also undefined: the requests take different locks, so the
  under-lock check can't see the other one. The AI agreed: it broke NFR-3, and the cross-dealership
  case had no mapped outcome. **Corrected** (applied after the human's earlier "yes" for review
  fixes of this kind): `architecture.md` §3.1 now holds the single booking order. Validate the
  shape, replay a matching stored result (no lock), apply reference and time-sensitive rules to
  new bookings only, lock, run the under-lock key check for simultaneous copies, then check and
  insert. A unique-key violation on insert maps to the key-reuse error. §3.2 has new failure rows,
  §3.4 a table of the key cases, and data ownership now stores a request fingerprint with the key.
  ADR 0005 rule 3 links to the order, and its diagnosis separates key violations from bay or
  technician `23P01`. ADR 0003 has two new tests (retry after the start time; key reuse across
  dealerships).
- Lesson: idempotency replay must come before any rule that depends on the current time or on
  changing state. Otherwise a retry can't return the original result.

**Verification:** external facts were checked against official docs before writing, not from
memory. PostgreSQL docs (fetched by a subagent): exclusion constraints, the WHERE predicate,
btree_gist, tstzrange and `[)`, 23P01, FOR UPDATE, advisory locks, the versioning page. Npgsql
range mapping. Microsoft Learn MCP: .NET 10 LTS until November 2028, ASP.NET Core Problem
Details and .NET 10 validation, SQL Server `sp_getapplock`. The check corrected one assumption:
PostgreSQL 19 is already released, so the ADR pins 18 deliberately. Claims that could not be
verified were softened or removed (SQL Server licensing and image size, Aspire features, the
idempotency-key header's standards status). Every FR and NFR is traced to a flow in the HLD
verification section. A script checked relative links: none broken (the only hit was the
template placeholder). Mermaid diagrams were not rendered.

**Lessons learned:**
- Checking the docs found that "current" PostgreSQL had moved on (19.0 released days ago).
  Version claims must come from the versioning page on the day, not from memory.
- **Human decision on Q-1 (2026-11-28):** Option A. The AI showed both options with their costs
  before approval. Option B (store every outcome for 24 h) would match NFR-3's original wording,
  but would need a key store, a cleanup job (a new component, so an ADR) and 49 extra writes per
  burst while the lock is held. Applied: `requirements.md` NFR-3 reworded and AC-13 added;
  `capacity.md` C-15 set to `rejected` (kept for history) and the key storage row updated;
  `architecture.md` Q-1 marked resolved, data ownership updated, R-9 removed.
- Correction to the AI's own Q-1 write-up: it said a re-evaluated rejection "may succeed if a
  slot freed up". Within the current scope, booked slots never free up (cancellation is out of
  scope). So a retried rejection gives a different answer only after a transient failure (e.g.
  lock timeout) or when the start time has since passed. AC-13 therefore tests the realistic case
  (rejected again, nothing stored), not "succeeds after a slot frees".
- **Approval (2026-11-28):** the human reviewed the HLD and ADRs, corrected several points
  directly in the files, and approved the HLD and ADRs 0001–0006. The human's exact edits are in
  the git diff of the commit that contains this entry; the AI did not reconstruct them here. One
  visible change: the `Deciders` line was removed from ADRs 0001 and 0003–0006. Follow-up edits
  by the AI: status lines set to `Accepted`/`Approved`, the ADR index updated, and
  `docs/tooling.md` updated (.NET SDK, Docker and PostgreSQL 18 approved; Microsoft Learn MCP in
  use; Database MCP status filled in as deferred). From now on these ADRs are immutable: a
  change needs a new, superseding ADR (AGENTS.md §5).

### Entry 5 — Phase 3: detailed design

- **Approval (2026-11-28):** the human approved the move to Phase 3. The AI proposed this order,
  taken from the follow-ups in the accepted ADRs and the HLD: (1) data-access library ADR,
  (2) data model, (3) concurrency details (lock statement, lock timeout, constraint definitions,
  `23P01` mapping, Q-2 pick rule), (4) API contract, (5) project and namespace layout, (6) test
  strategy. The planned `dotnet-development` and `database-design` skills are deferred until the
  data-access ADR is decided, so they don't name an unchosen library.
- Housekeeping: this log had never been committed, although Entry 4 refers to "the commit that
  contains this entry". It is committed at the start of Phase 3. Commit `dca397d` adds the HLD
  and ADRs as new files, so the human's Phase 2 edits are mixed in with the AI drafts there and
  cannot be shown as a separate diff. Entry 4's pointer to "the git diff" does not hold.
- **Data-access ADR (0007), planning.** The AI recommended EF Core 10 with the Npgsql provider
  (migrations, seeding and mapping built in), with the lock as explicit SQL. The human asked for
  a detailed pros-and-cons comparison of EF Core and Dapper. After reading it, the human chose
  **Dapper + DbUp**, because every statement in the booking transaction stays visible. The AI
  also recommended applying migrations at app startup (simplest, no topology change). The human
  chose a **one-shot migration job** instead, accepting a third, short-lived container. The ADR
  records that this extends ADRs 0001 and 0006 and supersedes neither.
- Correction to the AI's own question: the first options prompt said "none of the options model
  exclusion constraints". For EF Core that was not verified. The Npgsql EF docs that were read
  simply don't mention it. ADR 0007 says "not found in the Npgsql docs".
- Found while checking facts: the newest EF Core (11.0.0) and Npgsql EF provider (11.0.0) target
  .NET 11 only, and Npgsql 11.0.0 pulls `Microsoft.Extensions.*` 11.0.0 into a .NET 10 app.
  ADR 0007 pins Npgsql 10.0.4 for that reason. Lesson: "latest" packages can quietly assume a
  newer runtime than the one approved. Check target frameworks and dependencies, not just
  version numbers.
- Design point the AI added while drafting (not in the approved plan): option (b), packaging the
  migrator as a `migrate` mode of the API image, recorded and rejected in favour of a separate
  migrator image, so DbUp and the DDL scripts never ship in the API.
- **Verification:** facts checked through a web-fetch subagent (nuget.org, Dapper GitHub source,
  DbUp docs, npgsql.org, postgresql.org, docs.docker.com) and through Microsoft Learn MCP (EF Core
  transactions, `ExecuteSql`, migrations, connection resiliency; ADO.NET `BeginTransactionAsync`).
  Gaps recorded in ADR 0007: npgsql.org transactions page (404), DbUp PostgreSQL method names,
  Dapper `NpgsqlRange<T>` support, and the PostgreSQL docs read being the version-19 "current"
  pages.
- **Review comment (human) on ADR 0007 draft:** one insert can break two constraints. Two
  requests with the same key and vehicle, overlapping times, different dealerships: both pass
  their local checks, and the losing insert conflicts with both the unique key and the vehicle
  exclusion constraint. Mapping by error code would then return `VEHICLE_ALREADY_BOOKED` or the
  key-reuse error depending on which error PostgreSQL happens to raise, while `architecture.md`
  §3.4 promises key-reuse. **Human decision:** align on the key-reuse error. **AI check:**
  PostgreSQL 18 docs (via subagent) say a unique-index conflict waits for the other transaction
  to finish. They don't say whether exclusion constraints wait, or which error wins when both
  are broken. **Corrected:** ADR 0007 rule 4 now rolls back and looks up the key again after any
  key or vehicle conflict. Key outcomes take precedence, following the booking order. A
  deterministic double-violation test was added, and the exclusion-wait behaviour is recorded as
  an open assumption that the test settles.
- Reported, not edited: rule 4 narrows ADR 0005's "`23P01` on vehicle → `VEHICLE_ALREADY_BOOKED`"
  (accepted, immutable). The `architecture.md` §3.2 vehicle row also doesn't cover this case
  (approved doc). Both are waiting for the human's decision.
- **Human decisions (2026-11-28):** (1) record the narrowing of ADR 0005 inside ADR 0007, not
  through a superseding ADR, because ADR 0005's decision is unchanged; (2) amend `architecture.md`
  §3.2 now. Applied: the vehicle row now applies only when K is not stored, the key-reuse row
  covers both conflict types and links to ADR 0007 rule 4, and the HLD status line records the
  amendment.
- Lesson: when one write can break several constraints, the database's choice of error is not
  a contract. Map outcomes from the state you can re-read, in the precedence the design
  promises, not from whichever error arrives first.
- **Review comment (human) on ADR 0007 rule 2:** the draft made the lock timeout *optional*,
  but ADR 0005 and `architecture.md` §3.2 promise "busy, retry later" when the lock wait runs
  out. PostgreSQL's default `lock_timeout` is 0 (no limit). Without the setting, a waiter holds
  a pooled connection until another limit stops it and produces a different error. A burst at
  one dealership can then starve others through the shared pool. **AI check:** PostgreSQL 18
  docs (default 0; each lock acquisition is bounded separately, implicit locks included;
  `SET LOCAL` and `set_config(..., true)` are transaction-scoped) and Npgsql docs (Command
  Timeout 30 s, Maximum Pool Size 100) confirm the point. **Corrected:** rule 2 now always sets
  the timeout first, through `set_config('lock_timeout', @value, true)`, which takes a bind
  parameter so rule 5 holds. New rule 2a: the timeout is required configuration (the API fails
  to start if it's missing or zero) and must be less than the Command Timeout and the HTTP
  timeout. The pool size is set with it in the concurrency step. Added: tests for
  "lock timeout always applies" and "busy, and other dealerships unaffected", plus a pool
  exhaustion risk.
- Lesson: when an accepted design promises an outcome ("busy, retry later"), the implementation
  rule must make the mechanism mandatory and make sure it's the *first* limit reached. Leaving
  it optional silently hands the outcome to whichever other timeout fires.
- **Human instruction on lock timeout (follow-up):** make `lock_timeout` mandatory; apply it at
  transaction level with **`SET LOCAL`**; map `55P03` to the agreed retryable busy response with
  explicit rollback and connection release; add an integration test for contention and timeout.
  **Applied to ADR 0007:**
  - Rule 2 now uses `SET LOCAL lock_timeout = <n>` as the first statement after `BEGIN`. This
    replaces the AI's earlier `set_config(..., true)`. The AI chose `set_config` because it takes
    a bind parameter; the human chose `SET LOCAL`. Since `SET` takes a literal, rule 5 now names
    one exception: the validated integer value from configuration, never request input.
  - New rule 2b: `await using` for the connection and the transaction, an explicit `RollbackAsync`
    on every error path, a failed rollback logged without masking the original error, and the
    rule 4 key lookup after the rollback.
  - The `55P03` row now says: retryable busy response, never a server error, outcome logged as
    `busy` with the lock-wait time, nothing stored; exact HTTP status left to the Phase 3 API
    contract.
  - New five-part integration test: contention resolved within the timeout; timeout gives busy;
    a burst at one dealership doesn't affect another; rollback and connection release checked
    through `pg_stat_activity` and connection reuse; retry after busy is confirmed.
  **AI check:** Microsoft Learn, `DbTransaction.Dispose`: it "should rollback the transaction",
  but this is "provider specific, and should not replace calling Rollback". That supports the
  explicit rollback. PostgreSQL 18 (already checked): `SET LOCAL` lasts until the transaction
  ends and has no effect outside a transaction; unitless `lock_timeout` values are milliseconds.
- **Approval (2026-11-28):** the human accepted ADR 0007, after three review rounds (double
  violation, lock timeout made mandatory, `SET LOCAL` with explicit rollback and the
  contention/timeout test). Follow-ups applied by the AI: status set to `Accepted`; ADR index
  updated; `docs/tooling.md` gets an "Approved libraries" table (Npgsql 10.0.4, Dapper 2.1.100,
  dbup-postgresql 7.0.1) and a change-log row; `architecture.md` gets ADR 0007 in its decision
  table and the migrator job, the two database roles and the start order in the §8 deployment
  view, with the amendment noted on its status line. ADR 0007 is now immutable.
- Not done yet (each needs its own approval): the `dotnet-development` and `database-design`
  skills (AGENTS.md §10), and the lock-protocol check in `project-code-review` (ADR 0005 and
  0007 follow-ups).
