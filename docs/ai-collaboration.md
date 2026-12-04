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
| 2026-11-28 | 3 | UUID primary keys everywhere | Human (AI recommended) | Entry 6 |
| 2026-11-28 | 3 | Data model and concurrency details as one design document | Human (AI recommended) | Entry 6 |
| 2026-11-29 | 3 | data-model: booking transaction boundary made explicit (statements 4–10, one connection, one transaction); lock statement via `QuerySingleAsync<int>`; missing-lock-row integration test added. Whether this needs an ADR superseding ADR 0007 rule 2.2 is open (DM-3) | Human (requested) | Entry 7 |
| 2026-11-29 | 3 | DM-3: `QuerySingleAsync<int>` for the lock statement accepted as a detailed-design refinement; no ADR superseding ADR 0007 rule 2.2 | Human (AI recommended) | Entry 8 |
| 2026-11-29 | 3 | DM-2: architecture Q-2 (pick rule) marked resolved, pointing to data-model §10.4 | Human (AI recommended) | Entry 8 |
| 2026-11-29 | 3 | Data model and concurrency details (`data-model.md`) approved | Human | Entry 8 |
| 2026-11-29 | 3 | API contract published as Markdown plus an OpenAPI 3.1 document generated from the code (ADR 0008 drafted, Proposed) | Human (AI recommended Markdown only) | Entry 9 |
| 2026-11-29 | 3 | Generated OpenAPI both served (`/openapi/v1.json`) and committed at build time | Human (AI recommended) | Entry 9 |
| 2026-11-29 | 3 | Status mapping: 201 (replay same 201), 400, 422 rules / key reuse, 409 slot unavailable, 503 + Retry-After, 500, 404; Problem Details + `code` + `errors` + trace ID | Human (AI proposed) | Entry 9 |
| 2026-11-29 | 3 | `startAt` must be a whole minute (otherwise 400) | Human (AI recommended) | Entry 9 |
| 2026-11-29 | 3 | Phase 3 items 5 and 6 settled in the Phase 4 planning conversation, before tickets were written | Human (AI recommended) | Entry 10 |
| 2026-11-29 | 3 | Code layout: five projects (Api / Application / Domain / Persistence / Migrator); Persistence owns the whole booking-transaction method (`code-layout.md`, Proposed) | Human (AI recommended three projects plus a guard script) | Entry 10 |
| 2026-11-29 | 3 | Minimal APIs, not controllers | Human (AI recommended) | Entry 10 |
| 2026-11-29 | 3 | Tests get PostgreSQL from Testcontainers; xUnit v3 with WebApplicationFactory (ADR 0009, Proposed) | Human (AI recommended) | Entry 10 |
| 2026-11-29 | 3 | Phase 4 tickets sliced layer by layer (T0–T9 in `docs/plan/`) | Human (AI recommended walking skeleton plus vertical slices) | Entry 10 |
| 2026-11-29 | 3 | Code names renamed from `Usc.Scheduler.*` to `Keyloop.Scheduler.*` (projects, namespaces, solution), and `UscApiFactory` / `UscProblem` to `KeyloopApiFactory` / `KeyloopProblem`, in `code-layout.md`, ADR 0009 and `docs/plan/`. The fingerprint tag `usc-booking-v1` and the `USC:` commit prefix are unchanged | Human | Entry 10 |
| 2026-11-29 | 3 | Fingerprint layout tag renamed `usc-booking-v1` → `keyloop-booking-v1` in `api-contract.md` §6 (still Proposed); test vectors recomputed (shell `shasum` and Python, both `e4c0b2ca…581e` / `b0865242…c516`, 187 bytes); `code-layout.md` and T3 updated. The `USC:` commit prefix is unchanged | Human | Entry 10 |
| 2026-11-29 | 3 | ADR 0009 accepted: xUnit v3 on Microsoft Testing Platform, WebApplicationFactory (Mvc.Testing 10.0.15), Testcontainers.PostgreSql 4.17.0 ("LGTM now. approve on ADR 0009") | Human | Entry 11 |
| 2026-11-29 | 3 | ADR 0008 acceptance confirmed: OpenAPI 3.1 generated at run time and build time, committed at `docs/api/openapi.json`; both packages at 10.0.15 ("I actually approve it", in reply to the AI asking to confirm ADR 0008) | Human | Entry 11 |
| 2026-11-29 | 3 | `code-layout.md` approved (five projects, reference direction, exact names) | Human | Entry 12 |
| 2026-11-29 | 3 | `api-contract.md` approved, with four details added: duplicate property → `400 INVALID_JSON`; JSON `null` counts as missing (`REQUIRED`); `UNKNOWN_PROPERTY` keeps its catalogue position, body order inside it; 16 KB body limit with the framework `413` | Human (AI proposed the details) | Entry 12 |
| 2026-11-29 | 3 | AGENTS.md §5: `docs/plan/` added to the documentation tree (reason: Phase 4 tickets need a home that the tree lists) | Human | Entry 12 |
| 2026-11-29 | 3→4 | Phase 3 complete; Phase 4 (implementation) opened, starting with T1 | Human | Entry 12 |
| 2026-11-29 | 4 | Install the GitHub CLI (`gh`) as a dev tool, for PR status in Claude Code ("install gh for PR status") | Human | Entry 17 |
| 2026-11-30 | 4 | Approval to implement T6 ("execute implement plan on @docs/plan/T6-api.md") | Human | Entry 19 |
| 2026-11-30 | 4 | ADR 0010 accepted: Postman collection run with Newman 6.2.3, as an optional smoke test against Compose ("execute the plan", in reply to the AI's three options after it reported the audit result) | Human (AI recommended) | Entry 20 |
| 2026-11-30 | 4 | `init: true` for the API and migrator in Compose, to end the startup hang ("yes, apply option 1") | Human (AI recommended) | Entry 22 |
| 2026-11-30 | 4 | T6 accepted, with a pull request ("yes accept t6"). Merge `compose-init-fix` into `postman-api-smoke-tests` after T6 is settled. Leave this log uncommitted for now | Human | Entry 23 |
| 2026-12-02 | 4 | PR #12 review: the T8 tests keep their behavioural assertions in the PR gate and only record wall-clock thresholds (latency, lock-wait upper bounds) in the artifacts, instead of leaving `Category=Concurrency` out of CI | Human (AI recommended) | Entry 28 |
| 2026-12-02 | 5 | Do T9 with T8's interim results treated as final; F-1, DM-1 and T8's open items go into known limitations. The AI recommended starting only T9's parts that didn't depend on T8 | Human | Entry 29 |
| 2026-12-02 | 5 | Record the TestSupport members added by T8 and T9 in `code-layout.md` §3.6 without an ADR | AI, under the human's 2026-11-30 rule for implementation-level changes | Entry 30 |
| 2026-12-02 | 5 | F-T9-1: generate the two T4 test password markers at run time rather than exclude the files from T2-12's check | Human (AI offered both) | Entry 31 |
| 2026-12-02 | 5 | Assumption statuses (test-results §9): P-1, P-2, P-6 and P-10 confirmed with stated limits; P-3, P-4, P-8, P-9 confirmed; P-5 split (format and collision handling confirmed, client-side uniqueness open, no cross-customer isolation inferred); P-7 and P-11 stay open. Accepted ADRs unchanged | Human (AI proposed; the human narrowed P-1, P-2, P-5, P-6 and P-10) | Entry 31 |
| 2026-12-02 | 5 | F-1 and DM-1 stay as accepted known limitations | Human | Entry 31 |
| 2026-12-02 | 5 | Phase 5 sign-off, with follow-ups: bounded F-T9-2 investigation without speculative fixes, a second fresh-reader README check, the clean-clone default path if possible without disturbing the human's stack | Human | Entry 31 |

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

### Entry 6 — Phase 3: data model and concurrency details

- **Human decisions (2026-11-28):** UUID primary keys everywhere (AI recommended; reason:
  unguessable appointment IDs while there's no authentication, R-1). Phase 3 items 2 and 3 (data
  model, concurrency details) written as one document (AI recommended, because constraint names,
  lock target, grants and timeouts depend on each other).
- **Drafted:** `docs/design/data-model.md` (Proposed): schema in `scheduler`; composite foreign keys
  as database backstops for I-3, I-4 and I-6; the three exclusion constraints plus a dealership
  range index; roles `scheduler_owner` (migrator) and `scheduler_app` (API, least privilege)
  created by a PostgreSQL init script; seed data that reproduces the acceptance-example setup;
  time handling; and concurrency details: a lock on a separate `dealership_booking_lock` row (three
  options compared), `lock_timeout` 3000 ms < Command Timeout 10 s < HTTP 15 s, pool 80, and the
  deterministic pick rule (resolves architecture Q-2).
- **Evidence instead of assertion:** the AI ran the schema on a throwaway PostgreSQL 18.7 container
  (Docker and the PostgreSQL 18 image were already approved; scripts kept in the scratchpad,
  container removed). Results recorded in data-model §11. Three findings changed or confirmed the
  design:
  - Exclusion checks **do wait** for an uncommitted conflicting transaction. This settles ADR 0007's
    open assumption (it had been recorded as unverified because the docs don't say).
  - In the double violation, the reported error **depends on constraint creation order** (`23505`
    with this schema, `23P01` when the exclusion constraint is created first). This is empirical
    proof that ADR 0007 rule 4's re-lookup is required.
  - The ADR 0005 lock-protocol rules hold exactly as written: a separate read after the lock sees
    the winner's row; a combined statement or Repeatable Read sees stale data.
- Design finding from the docs check: locking the dealership row with `FOR UPDATE` would need
  `UPDATE` privilege on `dealership`, and conflicts with `FOR KEY SHARE`. That led to the
  separate lock table, where the API's `UPDATE` grant touches no business data.
- **Not verified yet** (Phase 4 tests listed in data-model §12): query plans at volume, storage
  per row with six indexes, Npgsql behaviour on pool exhaustion, time-zone data in the API image.
- Lesson: a short run against the real engine resolved two assumptions that the docs left open.
  When a design depends on engine behaviour, prototype it in a container before writing the
  design down.

### Entry 7 — Phase 3: booking transaction boundary and the lock-row invariant

- **Human request (2026-11-29):** make the transaction boundary explicitly cover statements 4–10
  on one connection and one transaction; consider replacing `ExecuteAsync` with
  `QuerySingleAsync<int>` for the lock statement, to enforce the lock-row invariant and fail fast
  when the row is missing; add an integration test for the missing-row case (server error,
  rollback, zero inserts).
- **AI correction of its own draft:** data-model §5 said "statements 4 to 8 run in one
  transaction". That was wrong: the insert (9) and the commit (10) are inside it too. Now fixed.
- **Evidence before adopting the suggestion:** the AI ran a scratchpad prototype (Dapper 2.1.100,
  Npgsql 10.0.4, PostgreSQL 18.7 in a throwaway container). `ExecuteAsync` returns `-1` whether or
  not the lock row exists, so the wording in ADR 0007 rule 2.2 ("as its own `ExecuteAsync`") would
  let a booking continue **unlocked** without any error. `QuerySingleAsync<int>` returns `1` and
  holds the lock, or throws `InvalidOperationException` before the insert. A further finding: that
  exception is client-side, so the server transaction is **not** aborted. The explicit rollback in
  ADR 0007 rule 2b is required for this case, not just defensive. Results are in data-model §11.
- **ADR conformance flagged, not fixed:** the design now departs from ADR 0007 rule 2.2's
  wording. The ADR was not edited (AGENTS.md §4–5). Raised as open question DM-3 for the human.
- Lesson: a rule that names a specific API call can quietly drop an invariant. "Must return
  exactly one row" needs a call that can see the rows.

### Entry 8 — Phase 3: data model approved

- **Approval (2026-11-29):** the human approved `docs/design/data-model.md` ("it is ok now.
  approve the doc"), including the Entry 7 revision.
- **Open questions settled at approval.** The AI asked about both, not assuming that approving the
  doc also settled them:
  - DM-3: detailed-design refinement (AI recommended). ADR 0007 is unchanged, and data-model §10.1
    is the reference for how statement 6 is called.
  - DM-2: architecture Q-2 marked resolved, pointing to data-model §10.4 (AI recommended).
    `architecture.md` status line notes the amendment.
- Remaining Phase 3 work: the API contract (Problem Details, busy-response status), and the
  test-strategy decision referenced in data-model §8.

### Entry 9 — Phase 3: API contract (brainstorm and drafts)

- **Request (2026-11-29):** "/superpowers:brainstorming the api contract", in plan mode. The AI
  read ADR 0003, requirements, architecture §3–4 and §7, ADR 0007 rule 4 and data-model first.
  Then it asked one question at a time, each where the answer changed what gets built.
- **Human decisions:** see the four decision rows above.
  - On the contract form, the human chose generated OpenAPI over the AI's "Markdown only"
    recommendation.
  - The human asked to clarify the contract's scope before choosing. The AI listed what is
    already decided elsewhere and what the contract decides, then asked again.
- **Facts checked before writing:**
  - Microsoft Learn MCP: OpenAPI generation needs `Microsoft.AspNetCore.OpenApi`; build-time
    output needs `Microsoft.Extensions.ApiDescription.Server`.
  - nuget.org (web-fetch subagent): both packages at 10.0.15 (11.0.0 targets .NET 11).
  - IETF Idempotency-Key draft -09: 400 / 422 / 409.
  - RFC 9457 and RFC 9110.
- **Finding that changed the ADR:** build-time generation **launches the app's entry point**
  with a mock server. Startup work that needs the database (the time-zone check in data-model §9)
  must be skipped during generation, or the build fails without a database. It became ADR 0008
  rule 3 and a "build without a database" check. Environment selection for build-time generation
  only arrives in .NET 11.
- **Drafted (Proposed):** `docs/adr/0008-openapi-document-generation.md` and
  `docs/design/api-contract.md`. ADR index updated.
- **Builder check** (fresh subagent; given only the documents and the repo). Six questions,
  sorted:
  - Already answered by the agreed Phase 3 order: the test stack (test-strategy item);
    minimal APIs vs controllers and the project layout (item 5).
  - Settled by the AI and marked as AI calls 12–15 in the contract: which error entries carry a
    `field` and in what order; the 15 s HTTP timeout returns `500 INTERNAL_ERROR`, not a bare
    `504`; booking database calls ignore request cancellation, so a commit is never cut off;
    the OpenAPI document declares the request type, the required header and one problem schema.
  - For the human: approval of both documents. No other open question.
- **Verification:** fingerprint test vectors computed two independent ways (shell `shasum`,
  Python `hashlib`), with matching hashes. Relative links in both files resolve.
- Lesson: generating something at build time can mean running the app at build time. Check what
  a build step executes before treating it as "just tooling".

### Entry 10 — Phase 3 close-out planning: code layout, test strategy, Phase 4 tickets

- **Request (2026-11-29):** "/superpowers:brainstorming now plan for the implementation detail
  based on what we have analyze here. break into multiple tickets from code scaffold to refine each
  ticket with acceptance criteria, testcases, workflow diagram, how to test document". Plan mode.
- **AI finding before planning:** two Phase 3 items were still open: item 5 (layout) and item 6
  (test strategy). The tickets' test cases depend on them. Also found: ADR 0008's file says Accepted,
  but the index says Proposed and there's no logged approval; `api-contract.md` is still Proposed.
  The human chose to settle items 5 and 6 in the same conversation (AI recommended).
- **Human decisions** (see the decision-log rows):
  - The human asked for a pros-and-cons comparison of three versus five projects, then chose
    **five projects** over the AI's three-project recommendation. Persistence owns the whole
    booking-transaction method, so the ADR 0005 lock protocol stays in one method.
  - Minimal APIs; Testcontainers; xUnit v3 with WebApplicationFactory (all AI recommended).
  - **Layer-by-layer** ticket slicing, over the AI's walking-skeleton recommendation.
  - AI calls stated without objection: `TimeProvider` with a hand-written fake; no assertion library
    (FluentAssertions v8 is commercially licensed); NFR-4 measured inside integration tests;
    `scripts/verify.sh` instead of CI; tickets in `docs/plan/`.
- **Facts checked before writing ADR 0009:**
  - nuget.org via a web-fetch subagent: xunit.v3 4.0.3 (brings `xunit.v3.mtp-v2`),
    Microsoft.Testing.Platform 2.5.3, Microsoft.AspNetCore.Mvc.Testing 10.0.15 and 11.0.0,
    Testcontainers(.PostgreSql) 4.17.0, xunit.runner.visualstudio, Microsoft.NET.Test.Sdk.
  - Microsoft Learn MCP: native MTP mode of `dotnet test` in the .NET 10 SDK (`global.json` test
    runner); WebApplicationFactory and `public partial class Program`; OpenAPI build-time options
    (`OpenApiGenerateDocumentsOptions --file-name`).
- **Finding that shaped the pins:** Mvc.Testing **11.0.0** targets net11.0 and needs
  `Microsoft.Extensions.*` ≥ 11.0.0. It's the same trap as Npgsql 11 in Entry 5, so 10.0.15 is
  pinned. MTP mode means `Microsoft.NET.Test.Sdk` and `xunit.runner.visualstudio` aren't
  referenced.
- **Drafted (Proposed):**
  - `docs/adr/0009-test-strategy.md`;
  - `docs/design/code-layout.md` (exact projects, references, signatures);
  - `docs/plan/README.md`: ticket index, dependency graph, global constraints, review focus, and
    traceability V-01..V-51, mapping every test the design names to exactly one owning ticket;
  - `docs/plan/T0`–`T9`: 158 test cases, each with acceptance criteria, a Mermaid workflow, how
    to test, and a definition of done.

  The human's "T8 verification + hand-off" was split into T8 (concurrency over HTTP) and T9
  (Phase 5 hand-off), so each stays reviewable.
- **Builder check** (fresh subagent, given only the tickets and design docs): ten questions plus a
  coverage cross-check. All were settled without a human decision; each fix is marked in the
  tickets.
  - Integration test assemblies now run one class at a time (shared DB and clock; ADR 0009 rule 3).
    The no-leak sweep runs inside `ProblemAssert` instead of "last".
  - T8-14 was infeasible with the seed (180 one-hour slots in 6 days): widened to 12 open days.
  - T6-21 and T6-27 inputs changed so that only the intended stage-3 rule fails. Stage 3 lists
    every checkable rule, so the original inputs also failed `START_IN_PAST` or
    `OUTSIDE_OPENING_HOURS`.
  - The key re-lookup after a rolled-back insert uses the same connection (one pool slot), as
    data-model §5 says. The draft's "new connection" wasn't in the design.
  - T6-18 timeouts fixed so that lock < command < HTTP still holds.
  - T9 durability builds a new factory after the container restart (the port can change).
  - `FakeClock` and `CapturingLoggerProvider` moved to T2, because T4 needs them.
  - A framework-produced `415` is rewritten to the contract shape (T7 `Accepts` metadata risk).
  - Outcome types nested to avoid name collisions; `Sql.SetLockTimeout` keeps all SQL in `Sql`.
  - Logging: one Persistence Error entry carries the diagnostics.
  - Coverage gaps closed:
    - V-47: a test that `lock_timeout` bounds implicit waits (T4-23);
    - V-48: a forced pool-timeout test (T8-15);
    - V-29: integration tests for the technician-overlap and FK/check rows (T4-13 theory, T4-24);
    - V-01 and V-38 split to single owners; V-49 owner moved to T9;
    - V-46 given a test ID (T8-16); the internal-identifier list added to the no-leak check;
    - the T7 pin check now greps for 11.x.
- **Raised for the human at T0** (AI calls on details the contract doesn't specify): a duplicate
  JSON property → `400 INVALID_JSON`; `null` → `REQUIRED`; the order of unknown properties within
  their catalogue group; a 16 KB request-size limit with the framework `413`.
- **Verification:**
  - A scripted relative-link and anchor check over `docs/`, `AGENTS.md` and `CLAUDE.md`: 0
    broken, apart from the template's `NNNN-title.md` placeholder, which was already there.
  - All seed UUIDs checked against the UUID format (15 values).
  - Test-ID uniqueness per ticket checked (no duplicates); weekdays and London DST offsets for the
    test dates checked with `python3` and `date`.
  - Not verified: Mermaid diagrams weren't rendered; no code was built. The transitive closure of
    the test packages and MTP compatibility are T1 acceptance criteria.
- Lesson: a reviewer reading the tickets cold found arithmetic and rule-interaction errors (slot
  capacity, stage-3 "list every checkable rule") that the author missed. Acceptance examples with
  exact expected lists need their inputs checked against every rule, not just the one under test.

### Entry 11 — Phase 3: ADR 0009 accepted

- **Approval (2026-11-29):** the human accepted ADR 0009 ("LGTM now. approve on ADR 0009"), after
  the Entry 10 builder-check fixes and the renames (`Keyloop.Scheduler.*`, fingerprint tag
  `keyloop-booking-v1`).
- **Follow-ups applied by the AI:**
  - ADR 0009 status set to `Accepted (2026-11-29)` and the ADR index updated;
  - `docs/tooling.md` "Approved libraries" gets xunit.v3 4.0.3, Microsoft.AspNetCore.Mvc.Testing
    10.0.15 and Testcontainers.PostgreSql 4.17.0, plus a change-log row.

  ADR 0009 is now immutable.
- **Not done** (each needs its own approval; still open in T0):
  - `code-layout.md` and `api-contract.md` approval, including the four contract details raised in
    Entry 10;
  - confirming ADR 0008's acceptance (its file says Accepted, its index row says Proposed);
  - the `docs/plan/` line in AGENTS.md §5;
  - the `testing`, `dotnet-development` and `database-design` skills;
  - the Phase 3 → Phase 4 transition.
- **Verification:** `grep` of the ADR status line, the index row and the three `tooling.md` rows
  after the edits: all present. No code exists, so nothing was built or run.

### Entry 12 — Interview system-design one-pager

- **2026-11-29 · Codex.** The human requested a one-page system design with an attached diagram. Codex composed the [Markdown source](design/system-design.md) and [printable PDF](design/system-design.pdf) from the design documents, accepted decisions, and Entries 3–4. The GenAI section traces the retry-order correction and the last-slot burst scenario to the original review.
- **Verification.** Ran `pdfinfo docs/design/system-design.pdf` → 1 A4 page. Ran `pdftoppm -scale-to 1250 -singlefile -png docs/design/system-design.pdf /private/tmp/kl-design-proof/final` and inspected the page, including diagram labels and the footer. A local content check resolved all five Markdown links and anchors and found all 14 expected labels in the PDF. End-to-end burst latency remains a planned implementation check.
- **ADR 0008 confirmed (2026-11-29):** asked to confirm ADR 0008 (file said Accepted, index said
  Proposed, no logged approval), the human replied "I actually approve it". The AI read this as
  confirming ADR 0008, the item it had asked about, and said so in its reply. Applied:
  - status line `Accepted (2026-11-29)`, index row `Accepted`;
  - `docs/tooling.md` gets both OpenAPI packages at 10.0.15, plus a change-log row.

  Still open in T0: `code-layout.md`, `api-contract.md` (with the four contract details), the
  AGENTS.md §5 line, the skills, and the Phase 3 → Phase 4 transition.

### Entry 13 — Interview revision after reader feedback

- **2026-11-29 · Codex.** The human rejected the initial summary and requested more technical depth in the design decisions. Codex rewrote the [source](design/system-design.md) and [PDF](design/system-design.pdf) around two competing bookings. The rewrite contrasts a local transaction with a reservation protocol, shows the recorded PostgreSQL 18.7 statement-visibility results, and explains cross-dealership overlap protection and retry handling.
- **Verification.** Ran `pdfinfo docs/design/system-design.pdf` → one landscape A4 page. Ran `pdftoppm -scale-to 1350 -singlefile -png docs/design/system-design.pdf /private/tmp/kl-design-proof/revised` and inspected the rendered page. All eight source links resolved and eleven PDF text checks passed. The database observations come from the earlier design experiment. The 50-request latency test is still planned.

### Entry 12 — Phase 3 complete; Phase 4 opened

- **Approvals (2026-11-29):** the human first replied "already accept". The AI didn't take that as
  approval of everything, because AGENTS.md §3 needs each approval logged. It asked which of the four
  remaining T0 items were meant. The human selected all four: `code-layout.md`; `api-contract.md`
  with the four details; the AGENTS.md §5 line; and the Phase 3 → Phase 4 transition.
- **Applied:**
  - `api-contract.md`:
    - status `Accepted (2026-11-29)`, and the header records the four details;
    - §1 gets a "Request size" row (16 KB, framework `413`);
    - §2.2: `null` counts as missing, and a duplicate property is `INVALID_JSON`;
    - §5.1: the order of `UNKNOWN_PROPERTY` entries is stated explicitly. This replaces the
      ambiguous "unknown properties come last", which the builder check flagged in Entry 10.
  - `code-layout.md`: status dated.
  - T6: the four calls now cite the contract instead of "AI call". The framework-`415` rewrite is
    the only one still open, to be confirmed in T6's report.
  - AGENTS.md §5 tree gets `docs/plan/`.
  - `docs/plan/README.md` status set to Approved; T0 set to Done; T1 set to Ready.
- **T0 acceptance criteria:**
  - AC 1–2: ADR 0008 and 0009, index and `tooling.md` (Entry 11);
  - AC 3: both design docs dated;
  - AC 4: AGENTS.md §5;
  - AC 5: the Phase 3 → 4 row above;
  - AC 6: the link check below.
- **Not done** (proposed in T0; each needs its own approval, and none blocks T1): the `testing`,
  `dotnet-development` and `database-design` skills, and the lock-protocol checklist in
  `project-code-review`.
- **Verification:** the relative-link check over `docs/`, `AGENTS.md` and `CLAUDE.md` (result in the
  AI's reply to the human); a `grep` of the status lines. No code exists yet, so nothing was built.

### Entry 14 — Phase 4: T1 solution scaffold (awaiting acceptance)

- **2026-11-29 · Claude Code (subagent-driven).** The human asked to "use subagent to execute the
  plan from T0". T0 was already Done, so execution started at T1 on branch `phase4-implementation`.
  The human chose to stop after each ticket for acceptance (AGENTS.md §3), and approved including
  their staged `.gitignore` line `docs/ai-collaboration.md` in T1's commit. This log stays local.
  - A Sonnet implementer subagent built T1: commits `167d89d` and `a0f190c`.
  - A separate Sonnet subagent ran `project-code-review` on the diff, with only the ticket, the
    controller rulings, the global constraints and the ADRs. It was not given the implementer's report.
- **Controller rulings on ambiguities in the ticket:**
  - `Directory.Packages.props` pins everything except the two OpenAPI packages, which T7 adds. T1's
    "all pins" conflicted with its own Out list and with T7's steps.
  - PackageReferences follow the code-layout §2 table plus the test packages, so the pin check
    covers every pin from T1 onwards.
- **Findings:**
  - `dotnet new sln` on SDK 10.0.201 creates `Keyloop.Scheduler.slnx`. code-layout §1 is updated.
  - MTP trait filter, verified against Microsoft Learn and `dotnet test --help`:
    `dotnet test --solution Keyloop.Scheduler.slnx --no-build -c Release --filter-trait "Category=Unit"`.
    No `Microsoft.NET.Test.Sdk` is needed, so ADR 0009's assumption holds. A filter that matches
    zero tests in a project exits 8, which is why each test project keeps a `Category=Unit` test.
  - `GetReferencedAssemblies()` alone misses an unused Npgsql PackageReference, because the
    compiler drops unused references. The architecture test also reads `deps.json`. Without it, AC3
    fails (RED evidence in the report).
- **Unplanned config added by the implementer.** The reviewer showed each one is needed by
  removing it in a scratch copy:
  - `nuget.config`: a second machine NuGet source triggers `NU1507`, which is an error under
    warnings-as-errors;
  - `CentralPackageTransitivePinningEnabled`: without it, Migrator resolved Npgsql 10.0.1;
  - a `CA1707` suppression scoped to `tests/**.cs`, for the mandated `Method__Condition__Result`
    test names.
- **Review verdict:** spec compliance ✅, quality Approved; 0 blocking, 1 should-fix, 4 nits.
  - Should-fix: code-layout §2 assumes Application can use
    `Microsoft.Extensions.Logging.Abstractions` "from the shared framework". That is false: it is not
    in `Microsoft.NETCore.App`, and a scratch build fails with CS0234/CS0246. **The human must decide
    before T5:** either an approved package pin, or an ASP.NET Core FrameworkReference in Application,
    which code-layout §2 forbids.
  - Nits:
    - test-only MTP resolves to 2.5.2, which NuGet marks "Legacy" (ADR 0009 expected 2.5.3);
    - the unplanned config above was not recorded in the ticket (now logged here);
    - a stale comment sits above the human's `.gitignore` line;
    - an unused `FrameworkReference` to ASP.NET Core in Domain is not caught by the architecture
      test.

#### Assumptions
- `nuget.config`, transitive pinning and the CA1707 test suppression are config, not new
  dependencies, so they need no ADR — status: open (human to confirm)
- MTP 2.5.2 ("Legacy") is acceptable for test-only use until a pin is approved — status: open

#### Risks
- Logging abstraction for Application is unresolved. High likelihood of blocking T5. Mitigation: the
  human decides before T5 starts.
- The architecture test misses an unused FrameworkReference. Low impact. Mitigation: T3 or the
  final review can extend it.

#### Verification
- Implementer ran `./scripts/verify.sh` and `VERIFY_SKIP_INTEGRATION=1 ./scripts/verify.sh` →
  both exit 0: `0 Warning(s)`, 7/7 tests, 6 pins OK, `ALL CHECKS PASSED`. It also ran a clean
  `git clone` of the branch at both commits → exit 0.
- The reviewer independently ran `./scripts/verify.sh` and
  `VERIFY_SKIP_INTEGRATION=1 ./scripts/verify.sh` → exit 0, 7/7, "pins OK: 6 pinned, none drifted".
  It ran `git archive HEAD` into a clean extract → exit 0. Scratch-copy experiments:
  - AC2: an unused variable → CS0219, exit 1;
  - AC3: Npgsql in Domain or Application → the architecture test fails;
  - T1-04: `Microsoft.Extensions.Hosting` 11.0.0 → verify.sh exits 1 at step 5;
  - T1-05: a format violation → exit 2 at step 2.
- Not verified: integration tests, because T1 has none. Testcontainers is first exercised in T2.

### Entry 15 — Phase 4: T1 accepted; outcome logging moved behind an Application port

- **Approvals (2026-11-29):** the human accepted T1. They also approved the three unplanned
  config additions (`nuget.config`, `CentralPackageTransitivePinningEnabled`, the test-scoped
  `CA1707` suppression) and the minor items from Entry 14. Their words: "other than this point. a
  approve".
- **Human decision on logging** (resolves the Entry 14 should-fix): "the application dependencies
  should have Domain and base .NET … BookingService calls an Application-owned IBookingOutcomeSink
  with a typed record containing only the facts permitted by code layout §5. Application
  determines the outcome and supplies the facts at the point where it knows them. An adapter in
  Keyloop.Scheduler.Api uses the existing logging pipeline and owns the [LoggerMessage] method,
  the log level, and the mapping to structured fields."
- **Applied** in commit `8006011` by an Opus docs subagent, from controller rulings:
  - names: `IBookingOutcomeSink.Record(BookingOutcomeFacts)` and `BookingOutcomeKind`, with
    `LoggingBookingOutcomeSink` and `BookingLog` in the Api. The Api's `ValidationFailed` event
    goes through the same sink, so there is one event path;
  - code-layout §1, §2, §3.2, §3.4, §4 and §5 revised; the Logging.Abstractions assumption is
    `rejected`, with the T1 evidence;
  - T5 tests assert on a recording fake sink. T6 gains the adapter and tests T6-40 to T6-44;
  - README V-43 is now split: T5 owns the facts, T6 owns emitting the event.
- **AI judgement, open for the human to overrule:** no ADR was drafted. AGENTS.md §4 lists
  observability as a cross-cutting concern. But no accepted ADR specifies where outcome logging
  lives, no dependency is added, and the NFR-7 event contract (EventId 1000, its fields, one event
  per request) is unchanged. Only the emitting project moves. If the human wants it, an ADR can
  record this retroactively.
- **Follow-up ruling:** T3, which already edits `ArchitectureTests`, adds a rule that Application
  must not reference `Microsoft.Extensions.Logging*`. The current test doesn't forbid it.
- **Verification:** grep of `Logging.Abstractions|BookingLog|IBookingOutcomeSink` over
  `docs/design` and `docs/plan`: every hit agrees with the decision. Relative-link check: 5 broken,
  all present before this change:
  - 4 in this log, pointing to `design/system-design.md` and `.pdf`, which the human deleted;
  - 1 placeholder in the ADR template.

### Entry 16 — Phase 4: T2 schema, migrator, Compose and test fixture (awaiting acceptance)

- **2026-11-29 · Claude Code (subagent-driven).** A Sonnet implementer built T2 (`7c346b5`) and
  fixed the review findings (`5fb0152`). During T2 the human switched the session model to Sonnet
  5.5, and the harness changed the commit trailer; `5fb0152` carries the new one.
- **Independent review** (fresh subagent, not given the implementer's report): spec ✅, quality
  "Needs fixes"; 0 blocking, 5 should-fix, 4 nits. It found three gaps by mutation: extra
  `scheduler_app` write grants, a superuser `scheduler_owner`, and a removed
  `WithTransactionPerScript()` all passed the suite.
- **Fix round 1 and scoped re-review:** all 5 findings addressed; no new Critical or Important
  breakage; 1 new minor.
- **Controller rulings, for the human to confirm or overrule:**
  - `CapturedLog` gets a `string Category`, and code-layout §3.6 is updated. The approved doc
    contradicted itself: §4 makes tests assert on a log category that §3.6 didn't record. T4 and T6
    need it.
  - ADR 0009 rule 3's `[assembly: CollectionBehavior(DisableTestParallelization = true)]` is a
    CS0619 compile error on xunit.v3 4.0.3. The code uses
    `[assembly: Parallelization(Mode = ParallelMode.None)]`. The accepted ADR is **not** edited.
    Only the T2 and T6 ticket text changed. The intent (integration assemblies run one test at a
    time) is unchanged; a probe showed it, and the reviewer reproduced it.
- **Departure from ticket text, judged correct by the reviewer:** the Compose healthcheck uses
  `pg_isready -h localhost`. The socket form reports healthy while the init script is still running.
- **Deferred nits:** the ticket's healthcheck text; `dotnet test <dir>` needs `--project` on this
  SDK (T2 onwards); `libgssapi_krb5.so.2` "Error:" lines in a successful migrator run; a redundant
  Migrator reference in `Persistence.Tests`.
- **Deferred minor from the re-review:** `PostgresFixtureStartupTests` is tagged `Category=Unit`
  but uses Docker when it's reachable, and it only guards the fix then.
- **Process notes:**
  - TDD was not strictly test-first in the first round; RED was shown afterwards in scratch copies.
    New tests in the fix round were shown failing against their mutations.
  - A Claude Code safety check blocked one `rm $S/*.sql` command. The implementer reports that none
    of it ran, and used fresh scratch copies instead.
  - The implementer wrote one temp file to `/tmp` instead of the scratchpad, then removed it.
  - Local images `kl-coding-challenge-api` and `-migrator` remain from the implementer's Compose run.

#### Assumptions
- The two controller rulings above — status: open (human)
- Containers may still start in unit-only mode, because lazy start would need sync-over-async with
  the §3.6 string properties. Docker isn't required — status: open

#### Risks
- Port 8080 is held on this machine by another stack, so the committed `8080:8080` fails here while
  it runs. It also publishes the unauthenticated API on all interfaces (the ticket's value). Low
  likelihood, medium impact once endpoints exist. Option: bind `127.0.0.1`.
- T2-11 to T2-13 (Compose and image checks) aren't part of `verify.sh`. T9 repeats the clean-clone
  check.
- The role tests don't cover memberships usable only through `SET ROLE`. Low.

#### Verification
- Re-reviewer, at `5fb0152`:
  - `./scripts/verify.sh` → exit 0; 0 warnings; 56/56; 6 pins OK; `ALL CHECKS PASSED`.
  - `VERIFY_SKIP_INTEGRATION=1 ./scripts/verify.sh` → exit 0; 13/13. The same with image pulls
    forced to fail → exit 0; 13/13.
  - With pulls forced to fail, the integration tests fail loudly: 42 of 43 (T2-03 needs no database).
  - The new tests for findings 1, 3 and 4 fail against their mutations in scratch copies.
- First reviewer, at `7c346b5`: T2-11 and T2-13 from a clean volume under its own Compose project
  on port 18081: migrator `Exited (0)`, API running, re-run applies nothing, zoneinfo present.
  T2-12 grep: no hits.
- Not verified: `docker compose up` with the unmodified port 8080; a cold-cache image build; amd64;
  a Windows checkout. Compose wasn't re-run after the fix round, which changed nothing it builds.

### Entry 17 — Tooling: GitHub CLI installed

- **Request:** "install gh for PR status". Treated as the `AGENTS.md` §3 approval for a new
  external tool.
- **Done:** `brew install gh` (2.106.0); `docs/tooling.md` updated. The AI did not sign in, create
  a token, push or open a PR.

#### Assumptions
- The request approves the CLI only, not a particular sign-in method or token scope — status: open

#### Risks
- The default browser sign-in asks for broader access than the one-repository token in
  `docs/tooling.md`. Medium impact. Mitigation: use a fine-grained token, or the human accepts the
  broader scope explicitly.

#### Verification
- Ran: `gh --version` → `gh version 2.106.0 (2026-11-25)`.
- Ran: `gh auth status` → "You are not logged into any GitHub hosts", exit 1.
- Ran: `git ls-remote --heads origin` → `main`, `main1`, `master`; no `phase4-implementation`.
- Not verified: PR status in the Claude Code footer. It needs sign-in and an open PR.

#### Correction and lesson
- The AI suggested running the token sign-in command in the chat (`!` prefix). The command was run
  with a token added as an argument, so the token entered the session transcript. `gh` rejected
  the argument. The AI did not use the token and advised revoking it — revocation: not yet confirmed.
- Lesson: run any command that handles a secret in a separate terminal, never in the AI session.

### Entry 18 — GitHub CI and Claude PR review guidance

- **2026-11-29 · Codex.** The human asked how to set up GitHub CI and Claude PR review. Codex
  outlined a required job that runs the existing `scripts/verify.sh` and a separate advisory
  review job that checks the diff against the accepted ADRs. The workflow was provided as guidance.
- **Verification.** Parsed the example with Ruby's YAML parser and checked the PR event, verification
  command, and Claude job's read-only contents permission. A hosted run and a PR comment still
  need to be confirmed on GitHub.

### Entry 19 — Phase 4: T6 Api (awaiting acceptance)

- **2026-11-30 · Claude Code.** Implemented T6 test-first on branch `phase4-t6-api` (local commits
  only). `scripts/verify.sh`: 523 tests, none failed or skipped.
- **Where the plan didn't hold:** `TryParseExact` accepted offsets that aren't RFC 3339;
  `AddPersistence` throws before `ValidateOnStart` could run; three startup-step tests needed the
  endpoints. Details are in the T6 ticket's implementation record.
- **AI corrections of its own work:** the first leak check was case-insensitive and rejected a
  contract code. A mutation survived and showed that a code comment was wrong: a small body written
  with a cancelled token still arrives, and only a large one was cut short. The AI's manual log
  check missed that the outcome times had no zone.
- **Independent review** (fresh subagent, `project-code-review`): approve with changes, nothing
  blocking. Should-fix, **fixed** test-first: the JSON console wrote the outcome times as
  `12/07/2026 09:00:00`. Five nits **deferred**, listed in the ticket.
- **For the human to confirm:** the framework `415` rewritten to the contract shape; the Api's
  telemetry guard (one more silent catch) and the suppressed framework exception log; JSON console
  logging; a `500` for a booking that outlives its request timeout.

### Entry 20 — API smoke tests with Postman and Newman (ADR 0010)

- **2026-11-30 · Claude Code.** The human asked for API test scripts to run with Postman against
  `docker compose`. The repo had none. The human chose Postman plus Newman and approved the plan.
  ADR 0010 was drafted as `Proposed`; the AI then ran `npm audit` (148 packages, 19
  vulnerabilities, 1 critical), reported it, and the human accepted ("execute the plan").
- **Delivered** on branch `postman-api-smoke-tests` (local commits only): a collection in
  `tests/api/postman/`, `scripts/api-smoke.sh`, `tests/api/README.md`.
- **Where the plan didn't hold:** the planned AC-6 variant would also have reported
  `VEHICLE_ALREADY_BOOKED`, so a three-booking arrangement replaced it. The planned date range
  made collisions between reruns too likely, so it was widened.
- **Independent review** (fresh subagent, `project-code-review`): approve with changes, nothing
  blocking. **Fixed**, each shown failing on the reviewed commit first: the AC-7 response check
  counted requests that got no response; burst replies weren't checked in full; folder reruns and
  AC-12 could use variables kept from an earlier run; a trailing slash or a bad wait value broke
  the script. Also fixed: the AC-13 difference is now stated, one request was renamed, and the
  untested Postman app steps are marked as untested.
- **AI correction of its own work:** the AI said the run passed again after it stopped and
  restored the stack. Its output had no result line, and the run had not passed.
- **Found in product code, not fixed:** if the API starts while the database is unreachable, it
  logs `Hosting failed to start` and an unhandled exception, but the process stays running at
  about 100% CPU. `docker compose up -d` didn't recover it; `docker compose restart api` did.
  Reproduced once by the AI; the cause wasn't investigated.
- **For the human:** ADR 0010 rule 5 says no Postman account or cloud sync is needed. That isn't
  verified, and the reviewer found Postman material suggesting sign-in may be required. The
  accepted ADR was not rewritten.

### Entry 21 — Investigation: the API container hangs on a startup failure (corrects Entry 20)

- **2026-11-30 · Claude Code.** The human asked for the hang in Entry 20 to be investigated. No
  repository code was changed.
- **Correction:** Entry 20 calls it a product code problem, and the AI later proposed handling it
  as a T6 bug. Neither holds. A one-line .NET program that only throws, with no code from this
  repository, hangs the same way.
- **Cause, as far as shown:** when a .NET 10.0.15 process is process 1 in its Linux container
  (linux/arm64, Ubuntu 24.04, Docker Desktop), an unhandled exception doesn't end the process.
  The same images exit with code 134 under `--init`. The stuck process catches `SIGTRAP` but not
  `SIGABRT`. [dotnet/runtime issue 118049](https://github.com/dotnet/runtime/issues/118049),
  read through a web-fetch subagent, describes the likely loop; the AI didn't trace it.
- **Scope:** any unhandled exception in a process-1 .NET container. Two API startup failures
  were reproduced. The migrator exited properly in the two failures tried, because it handles
  them itself.
- **Fix, tested but not applied:** `init: true` for the service in Compose. Through the repo's
  Compose file, the API stayed running after 30 s; with an `init: true` override it exited 134.
- **Not verified:** linux/amd64; which .NET release will carry a runtime fix.

### Entry 22 — Compose: `init: true` so a failed startup ends the container

- **2026-11-30 · Claude Code.** The human approved option 1 of the three put to them after
  Entry 21 ("yes, apply option 1"). Branch `compose-init-fix`, local commits only.
- **Changed:** `init: true` for the API and the migrator in `docker-compose.yml`; a new check,
  `scripts/check-startup-exit.sh`, seen failing before the change; the hang note in
  `tests/api/README.md`. The AI judged that no ADR is needed; the reviewer agreed. The human can
  overrule.
- **Verified:** the stopped-database case now exits 134, and `docker compose up -d` recovers it;
  a clean-volume start in a temporary project passed the smoke tests; `scripts/verify.sh`: 523
  tests, none failed.
- **Independent review** (fresh subagent, `project-code-review`): approve with changes, nothing
  blocking. **Fixed**, shown failing first: the AI's comment that the migrator couldn't be made to
  crash was false, so that path was untested; a failing `docker inspect` could give a pass. Also
  updated: the init check for both services, two comments and an outdated hint in
  `api-smoke.sh`. The fixes weren't reviewed again.
  The orphan-container warning on a passing run is gone too: each probe is removed as soon as it
  has been checked, and the last plain run showed no warning.
- **Deferred nits:** the check doesn't test the restart policy; a failed check doesn't print the
  probe's log.
- **Seen, not changed:** the T2-12 password scan, run as written, matches two fake test strings
  (`not-to-be-echoed`) in `Persistence.Tests`. T9 re-runs that scan.
- **Not verified:** linux/amd64.

### Entry 23 — T6 accepted; pull request; branch merge

- **2026-11-30 · Claude Code.** The human: "yes accept t6. let's create a pr on fit" (read as
  "on it"); "no do not commit it" (this log); "settle t6 first then merge compose-init-fix into
  postman-api-smoke-tests".
- **Done:** T6 ticket marked accepted (`6261ea1`); `scripts/verify.sh` on that commit: 523 tests,
  none failed. Pushed `phase4-t6-api` and opened
  [PR #9](https://github.com/ntt995/keyloop-unified-service-scheduler/pull/9). Then fast-forwarded
  `postman-api-smoke-tests` to `compose-init-fix`, locally; not pushed.
- The four AI choices listed in Entry 19 weren't addressed one by one in the acceptance.

### Entry 24 — PR #9 review follow-up: commit-after-timeout test

- **2026-11-30 · Claude Code.** The CI Claude review of PR #9 approved with changes: nothing
  tested a booking that commits after its request timed out. The earlier independent review had
  reported nothing blocking and the AI hadn't spotted the gap. The human approved adding the test
  ("yes").
- **Done:** one integration test (`8b3be47`, pushed to `phase4-t6-api`) that runs the real
  transaction only once the timeout has fired. No app code changed. It failed against three
  deliberately broken versions (late result returned; outcome not recorded as confirmed; retry not
  given the stored booking), then passed 8 repeated runs. `scripts/verify.sh`: 524 tests, none
  failed.
- **Not addressed:** that review's three nits.
- **Second CI review (on `8b3be47`):** approve with changes, nothing blocking. Its should-fix, that
  the new test would probably pass without the late-result guard, was reasoning only and is
  **wrong**: with the guard removed from the pushed commit, the test failed 5 of 5 runs
  (`Expected 500, got 201`), and it passed with the guard restored. Its nit is real and open: an
  empty `Idempotency-Key` gives `INVALID_IDEMPOTENCY_KEY`, a missing one `REQUIRED`; the contract
  doesn't say which an empty value gets.

### Entry 25 — Postman smoke tests: pull request and CI review follow-up

- **2026-11-30 · Claude Code.** The human: "check again the branch that we build the postman
  automation and submit a pr".
- **Done:** `postman-api-smoke-tests` was based on the T6 branch before its squash merge, so its
  five commits were rebased onto `main` (`0e695ea`), without conflicts. The old tip is kept locally
  as `postman-backup-pre-rebase`. Pushed and opened
  [PR #10](https://github.com/ntt995/keyloop-unified-service-scheduler/pull/10).
- **Verified on the rebased branch:** `api-smoke.sh` against a fresh Compose project on port 18080:
  exit 0, 101 assertions, 0 failed (AC-7: 1 × 201, 49 × 409); a rerun on the same database also
  passed. `check-startup-exit.sh`: exit 0, both services exited 134. `scripts/verify.sh`: 524
  tests, none failed, 0 warnings.
- **CI Claude review:** approve with changes, two should-fix findings, one nit. The AI checked both
  should-fixes and found them accurate: the startup-exit check runs in neither `verify.sh` nor
  CI, and the ADR 0010 follow-up to log the decision wasn't in the committed log. The AI
  recommended a CI job for the first and keeping the log uncommitted until hand-off for the
  second. The human answered "B", which the AI read as option B for both:
  - T9 now records the startup-exit check as a manual hand-off check (AC 9, T9-08).
  - This log, Entries 6 to 25, is committed in PR #10. That changes the "do not commit it" answer
    in Entry 23.
- **Not addressed:** the nit, a random-date helper copied seven times in the collection.

### Entry 26 — BUG-1: ADR 0011 accepted and the fix written (uncommitted)

- **2026-12-02 · Claude Code.** The human chose option A on 2026-11-30. The AI drafted
  [ADR 0011](adr/0011-insert-deadlock-is-a-vehicle-conflict.md) and, when the human said it
  made no sense that two dealerships should conflict, explained that the conflict is the **same
  vehicle** booked at two dealerships at once (A-7), not the dealerships. The human then said
  "ok option A" and, when asked for an explicit word, "accept ADR 0011".
- **Corrected before acceptance:** the AI's draft said the 50-request burst tests would catch a
  broken lock that this change could hide. They don't reliably: with the lock removed, T8-01
  passed and T8-02 failed. The ADR now says so and points to the deterministic test T4-09.
- **Done (working tree, not committed):** `InsertDeadlock` kind; `Classify` takes `raisedByInsert`
  so only a `40P01` from statement 9 is mapped; a `BookingInsertDeadlock` warning (event 2008);
  tests in `InsertErrorMapperTests`, `BookingDeadlockTests`, `BookingTransactionLogTests` and the
  schema test T4-25. Tests were written first and failed to compile or run before the code.
- **Verified:** Persistence tests 198 passed after the fix; `scripts/verify.sh` exit 0, 561 tests,
  none failed, 0 warnings (twice after the last change to the tests; one earlier run failed, see
  below); T8-04 in Debug, 20 of
  20 runs passed (7 of 20 failed before). Mutation: with the insert-only condition removed, the new
  test for a deadlock outside the insert fails; before that test existed, the mutation passed
  everything.
- **Flaky test found and fixed:** one full run failed because PostgreSQL aborted the test's own
  session instead of the booking, which its documentation says can't be predicted. The AI's test
  comment had assumed the earlier waiter always loses. The test's second session now waits 500 ms
  longer before closing the cycle.
- **Review:** fresh-subagent `project-code-review`: approve with changes, nothing blocking. Taken:
  a log message that overstated the outcome. Not taken: a test for a deadlock plus a failed
  rollback (optional; the path is shared with `23P01`).
- **Still waiting for the human:** edits to approved design docs (`data-model.md` §6,
  `architecture.md` §3.2, `api-contract.md` §4, `code-layout.md`), the commit, a push or PR, and
  decisions on F-1 and DM-1.

### Entry 27 — BUG-1: design documents amended and committed locally

- **2026-12-02 · Claude Code.** The human approved the design-document edits and a local commit
  ("approve on 1, 2"). The third item, F-1 and DM-1, was not decided, and a push or pull request
  wasn't approved.
- **Done:** the `40P01` rows added to `data-model.md` §6, `architecture.md` §3.2 and
  `api-contract.md` §4, and the new `InsertErrorKind` member and `Classify` signature to
  `code-layout.md` §3.2, each with an amendment note in its status line (ADR 0011 follow-ups).
  Documentation only: `scripts/verify.sh` wasn't re-run after these edits, and no code changed.
- **Committed locally in two commits:** the BUG-1 fix (ADR, code, tests, design docs, ticket, this
  log), then the interim T8 work (concurrency tests, `test-results.md`, fixture helper), which is
  **not** a finished T8.

### Entry 28 — PR #12 review follow-ups (corrects Entry 26)

- **2026-12-02 · Claude Code.** The CI review on PR #12 (`claude-review` job) ran three times.
  The human asked for its `[should-fix]` findings to be fixed and approved each push to the PR
  branch.
- **Correction to Entry 26:** Entry 26 says the deadlock test's second session "now waits 500 ms
  longer before closing the cycle". That made the order likely, not certain. The review asked for
  a deterministic order. The second session now runs `SET LOCAL deadlock_timeout = '30s'`
  (allowed by a new `PostgresFixture.AllowOwnerToSetAsync`, which grants the owner role
  `SET ON PARAMETER`), so it can't run its deadlock check first, and the delay is gone. One
  assumption remains, stated in the test: the cycle closes within the booking's 1 s
  `deadlock_timeout`. If it doesn't, the test fails; it can't pass wrongly.
- **T8-04 evidence:** T8-04 and T8-05 now record `roundsEndedInADeadlock` from the server log. In
  one Release run, T8-04 reached the deadlock path in 1 of 20 rounds; T8-05 in 0.
- **CI timing:** the review found wall-clock thresholds gating every PR on shared runners. The AI
  offered three options and recommended keeping behavioural assertions while recording the
  thresholds. The human chose that (decision log). Upper bounds in T8-03, T8-07, T8-08, T8-09,
  T8-14 and T8-15 are now recorded only; lower bounds that show the timeout ended a wait stay
  (`test-results.md` section 5).
- **Stale status text:** `test-results.md` and `T4-persistence.md` said the BUG-1 fix was
  uncommitted or awaiting review. Updated to cite PR #12, not commit hashes: the repo
  squash-merges, so branch commits aren't reachable from `main`. ADR 0011 says the
  burst tests "aren't committed yet"; they now are, and this is recorded in `test-results.md`, not
  in the Accepted ADR.
- **Independent review before the last push:** fresh-subagent `project-code-review` of the whole
  PR plus these edits: approve with changes. Taken: its one `[should-fix]` (the status lines first
  cited commit hashes, which a squash merge would orphan), and two nits (T8-05's deadlock count
  can't test the same-key assumption; the results date and the T4 "Open bugs" heading). Not
  taken: giving `scheduler_app` a longer `deadlock_timeout` in the deadlock test. An earlier review
  said a comment naming the remaining 1 s window was enough, and the test fails loudly if it's
  missed.
- **Verified:** see the commits on PR #12. Each push was preceded by `scripts/verify.sh` exit 0
  (561 tests, none failed); the PR's Verify .NET check passed on the second push.

### Entry 29 — T9 hand-off checks, README and final report

- **2026-12-02 · Claude Code.** The human asked for T9. T8 was still interim, so the AI asked how
  to proceed and recommended starting only the parts that didn't depend on T8. The human chose to
  do T9 fully with T8's interim results treated as final (decision log). Branch
  `phase5-t9-hand-off`, local commits only.
- **Done:** the durability test (T9-01), explicit volume tests for plans and storage (T9-02 to
  T9-04), `scripts/clean-clone-check.sh` (T9-05), the README, `known-limitations.md`, and the T9
  part of `test-results.md` with proposals for the open assumptions (section 9).
- **AI choices recorded as deviations** (T9 ticket, implementation record): volume tests in
  `Persistence.Tests`, because the SQL is internal to Persistence; 1.31 M rows instead of the
  46.8 M-row full table; the volume tests marked explicit so `verify.sh` never loads the data.
- **The human's own Compose stack was running on port 8080** throughout. The AI left it alone: the
  clean-clone check takes a port setting, and the startup-exit check and the README check ran from
  throwaway clones under their own project names.
- **Corrections during the work:** the clean-clone script's first run stopped at its own `.env`
  check, which matched comment lines (fixed). A plan-test mutation run overwrote the recorded plans,
  so the volume tests were run again on the restored code.
- **Found and not fixed (outside T9, awaiting the human):** F-T9-1, T2-12's password check finds two
  test markers; F-T9-2, T8-15 failed once because PostgreSQL cancelled a waiting booking's
  statement ("user request"), cause unknown.
- **README check (T9-07):** a fresh subagent followed it literally. Everything matched; it found
  four gaps (SDK needed for tests, another port, expected `libgssapi_krb5` log lines, formatted
  output), fixed afterwards. The `libgssapi_krb5` explanation was checked on Microsoft Learn
  ("Kerberos package removed from Alpine and Debian images").
- **Verified:** `scripts/verify.sh` exit 0 (565 tests: 562 passed, 3 skipped). Details in
  `test-results.md` section 10.

### Entry 30 — T9 independent review and follow-ups

- **2026-12-02 · Claude Code.** A fresh-subagent `project-code-review` of the whole branch:
  approve with changes, nothing blocking. It re-ran the T9-01 test and the password check itself,
  and didn't run the Docker scripts or the volume tests (by instruction: the human's stack was
  running).
- **Taken:**
  - The T9 ticket now says AC 5 is open (F-T9-1) and sign-off depends on the human's decision.
  - L-14 corrected: the pass/fail T8 suite did run on the BUG-1 fix, three times in `verify.sh`
    (2 passed, 1 failed on T8-15); what wasn't repeated is the measured runs and mutations.
  - `code-layout.md` §3.6 lists the TestSupport members T8 and T9 added, recorded without an ADR
    under the human's 2026-11-30 rule for implementation-level changes (test support only; no
    accepted ADR contradicted).
  - Smaller fixes: the indexes' share (71%, not 72%), README wording (SDK roll-forward, tests per
    project, "every test"), the T9 commands, P-10 reworded to "confirmed, as an upper bound", two
    more "not verified" items, the clean-clone script (a failed booking request now prints
    `booking:` and `FAIL`; port range; base-10 numbers), and `SET TIME ZONE 'UTC'` in the volume
    load.
- **The review's durability nit found a real gap.** Asked to assert `synchronous_commit = on`, the
  AI added the assertion and it failed: Testcontainers starts PostgreSQL with `fsync`,
  `full_page_writes` and `synchronous_commit` off. The first T9-01 had passed on a server that
  didn't flush commits. `PostgresFixture.WithDurableSettings()` now turns them back on for T9-01,
  which asserts them. The other integration tests keep the fast settings.

### Entry 31 — Phase 5 sign-off and the human's follow-ups

- **2026-12-02 · Claude Code.** The human signed off Phase 5 and decided the open items: F-T9-1 by
  generating the test markers at run time; the assumption statuses, with narrower wording than the
  AI proposed for P-1, P-2, P-5 (split in two), P-6 and P-10; accepted ADRs unchanged; F-1 and DM-1
  kept as accepted known limitations. The human also asked for a bounded F-T9-2 investigation
  without speculative fixes, a second fresh-reader README check, the clean-clone default path if
  possible without disturbing their stack, and clear statements of the durability and full-scale
  plan limits (decision log).
- **F-T9-1:** both tests build their connection string with `NpgsqlConnectionStringBuilder` and a
  per-run `Guid` marker. The T2-12 check has no hits; a mutation that leaks the connection string
  still fails the test.
- **F-T9-2, bounded:** the code paths that could cancel the statement were ruled out, and the
  PostgreSQL 18 source showed a possible race in `ProcSleep`. A throwaway program on a throwaway
  `postgres:18` container ran 2,800 trials and never reproduced it. The AI first wrote L-16 as if
  the app had been ruled out; the independent review pointed out that an Npgsql path was never
  examined and that the log line fits any cancel, and the text now says so. Nothing was fixed.
- **Clean-clone default path:** the human's stack held 8080, so the AI ran the script unchanged
  inside a throwaway `docker:dind` container (own daemon and ports, empty build cache), then again
  on the host after the stack had stopped. Both passed. The `docker:dind` image was pulled for this
  one check; it isn't used by the project.
- **README, second check:** a fresh subagent followed it on a clean clone; all 12 steps matched and
  `verify.sh` passed. Its six small gaps were fixed afterwards.
- **Independent review of the follow-up commit:** approve with changes. Taken: L-16 narrowed;
  the closing report, T9 ticket, F-1/DM-1 wording and capacity C-18 made consistent with the
  decisions; run counts reconciled (1 failure in 26 known runs of T8-15); source revision named.
  **Left for the human:** DM-1 stays an open design question in data-model §13 (only its `500` is
  accepted), and capacity's "revisit when a turn takes more than about 10 ms" trigger: Release
  measured 0.6–3.8 ms, the slowest Debug burst 10.7–11.9 ms.
- **Verified:** `scripts/verify.sh` exit 0 at the end (565 tests: 562 passed, 3 skipped).

### Entry 34 — Booking horizon: 6 months (requirements A-12, ADR 0012)

- **2026-12-03 · Claude Code (Claude Opus 5.5).** The human noticed the README's example booked a date
  in 2030 and asked to limit bookings to 30 days ahead. Before any change, the AI pointed out what
  that touches (approved FR-1 and contract, a new error code, test clocks, the Postman collection's
  far-future dates) and asked four questions. The human chose: a rolling limit from the injectable
  clock, a fixed constant, Postman dates at fixed offsets with a fresh database per run, and
  design docs first.
- **Changed mind:** after the 30-day amendments were drafted, the human set the limit to **6
  months**. The AI chose calendar months counted in UTC (`AddMonths(6)`) over a fixed 180 or 183
  days, and recorded that choice as an open assumption in A-12. It also recomputed the capacity hot
  set (up to ~7.8 M rows, ~10 GB with reference data).
- **Human decisions:** approved the amendments (requirements FR-1, AC-14, A-12; capacity C-13
  confirmed; contract `START_TOO_FAR_AHEAD`; architecture §3.2; code-layout). Listed the volume
  test, sized for 30 days, as part of known limitation L-17 instead of re-running it. Accepted
  ADR 0012, which supersedes ADR 0010 decision 6. Asked to commit only this change, not the
  uncommitted system-design work (Entries 32–33).
- **Independent review** (fresh subagent, diff and requirements only): code and tests correct;
  request changes. Taken: the README's `DAY` line had a trailing `#` comment that interactive zsh
  doesn't treat as a comment, so `DAY` came out empty (reproduced, fixed); the Postman change
  contradicted accepted ADR 0010 without a superseding ADR (ADR 0012 drafted, then accepted);
  rerun collisions span about 11 weeks, not one; a stale "no upper limit" comment in
  `BookingService`; contract replay wording; P-11 and the AC traceability line.
- **Verified:** `scripts/verify.sh` exit 0 (577 tests: 574 passed, 3 skipped). `api-smoke.sh` on
  a separate Compose project with a new volume: 104 assertions, 0 failed; a rerun on the same
  database: 49 failed, as ADR 0012 states. README commands: `201`, replay `201` with the same `id`,
  `409`. Details in test-results §11.


### Entry 35 — Intermittent CI failure: `FaultyNetwork` disposal races

- **2026-12-04 · Claude Code (Claude Opus 5.5).** The human asked about a failed check on PR #16,
  which changes only the README, docs and images. The failing test,
  `BookingLoggingFailureTests.Execute__FailedLookupAfterAConflictAndLoggerThrows__StillThrowsTheConflict`,
  threw `InvalidOperationException: Not listening` from the test relay `FaultyNetwork`.
  `DisposeAsync` cancels and then stops the listener. If the accept loop is between accepts at
  that moment, its next accept hits the stopped listener, and only `OperationCanceledException`
  was caught. This test is the most exposed because `thenRefuseConnections` keeps the loop
  accepting while Npgsql retries. The new stress test also exposed a second race: a relay cancelled
  while connecting to PostgreSQL. Both now count as disposal only once `_stop` is cancelled, so
  real failures still surface. The fix is on its own branch, because the README PR didn't cause
  the failure.
- **Test:** `FaultyNetworkTests` (Unit, no database) disposes 500 relays while connections keep
  arriving. It is probabilistic. A first version without pacing ran macOS out of ephemeral ports.
  The test was paced instead of having the relay swallow real connect errors.
- **Independent review** (fresh subagent, diff and failure only): approve with changes. Taken:
  the stress test leaked its connect loop when disposal threw (now cancelled and awaited in
  `finally`); the accept filter listed redundant exception types (`ObjectDisposedException` is an
  `InvalidOperationException`; `SocketException` was never seen) and is trimmed.
- **Verified:** without the fix, the new test failed 7 of 8 runs (the reviewer saw 18 of 20); with
  it, 15 of 15 passed. `scripts/verify.sh` exit 0 (578 tests: 575 passed, 3 skipped). Not yet run
  in CI.
