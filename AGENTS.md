# AGENTS.md — Shared instructions for AI agents and humans

This is the single source of truth for how work happens in this repository. It applies to every
AI agent (Claude Code, Codex, Copilot, etc.) and to human contributors. Tool-specific files such as
`CLAUDE.md` point here and must not repeat these rules.

This file covers **process and rules**. Design content lives in `docs/design/` and `docs/adr/`.
Link to those; don't copy from them.

---

## 1. Objectives and assessment scope

**Project:** The Unified Service Scheduler (domain: Ownership), an appointment scheduler that
replaces manual booking for vehicle servicing. Full brief: [`docs/assessment-brief.md`](docs/assessment-brief.md).

**Core requirements (from the brief):**

1. **Resource-constrained booking.** A user requests a service appointment for a specific
   vehicle, service type, and dealership at a desired time.
2. **Real-time availability check.** Before confirming, verify that a ServiceBay *and* a
   qualified Technician are both available for the *entire* service duration.
3. **Confirmed appointment record.** When the check succeeds, persist an Appointment that links the
   customer, vehicle, technician, and service bay.

**Not specified by the brief.** These were Phase 1 questions. Answers and remaining assumptions
are in [`docs/design/requirements.md`](docs/design/requirements.md). Use that file, not this list,
as the current source. Do not silently assume an answer:

- Delivery surface: UI, API only, or both.
- Authentication, identity, and roles (customer vs. dealership staff).
- Cancellation, rescheduling, no-shows.
- Notifications.
- Time zones and dealership opening hours.
- Expected scale and latency targets.
- How "qualified" is modelled (skills, certifications, service-type mapping).
- What happens when no slot is available (reject, or suggest alternatives).

**Assessment scope:** working software that meets the core requirements, plus the engineering
evidence behind it: requirements, design and trade-offs, ADRs, tests with real results, and a
traceable record of AI collaboration.

## 2. Engineering principles

1. **Meet the stated requirements simply.** Build what the requirements and approved
   non-functional targets need, and nothing speculative (YAGNI).
2. **Make trade-offs explicit.** Every significant decision names at least two real options and
   says why one won.
3. **Evidence over assertion.** A claim is only as good as the check behind it. "Should work" is
   not a result.
4. **Small, reversible steps.** Prefer changes that are easy to review and easy to undo.
5. **Secure by default.** Validate input at boundaries, apply least privilege, and never put
   secrets in code or the repo.
6. **Docs as code, single source of truth.** Documentation is versioned with the code. Each fact
   lives in one place and everything else links to it.

## 3. Phases and approval checkpoints

| Phase | Output | Exit gate |
|-------|--------|-----------|
| 0. AI engineering setup | This file, skills, tooling assessment, collaboration log | Human approves setup |
| 1. Requirements & capacity | Requirements doc, assumptions, capacity estimate | Human approves requirements |
| 2. Architecture | High-level design, ADRs for key decisions (incl. technology and storage) | Human approves each ADR and the HLD |
| 3. Detailed design | Data model, API contracts, concurrency/consistency approach | Human approves design |
| 4. Implementation | Code and tests, delivered in small increments | Each increment reviewed (`project-code-review`) and accepted |
| 5. Verification & hand-off | Test results, known limitations, final docs | Human sign-off |

**Explicit human approval is always required for:**

- Moving from one phase to the next.
- Accepting any ADR (status `Proposed` → `Accepted`).
- Choosing any technology, framework, database, or hosting/runtime model.
- Adding a new runtime or build dependency, MCP server, or external tool.
- Adding or substantially changing a skill or this file.

Record each approval in [`docs/ai-collaboration.md`](docs/ai-collaboration.md): date, what was
approved, and by whom.

## 4. Restrictions against unapproved architectural changes

An agent **must not** make an architectural change without an accepted ADR. A change is
architectural if it:

- adds, removes, or splits a component, service, or deployable unit;
- introduces or changes a datastore, schema ownership, or the data model's core entities and relationships;
- adds an integration, protocol, or message channel;
- adds an external dependency (library, service, or SaaS);
- introduces or changes a cross-cutting concern (authn/z, caching, messaging, transactions and
  concurrency control, observability);
- changes the deployment topology or runtime.

**When a task needs such a change:** stop, draft an ADR with status `Proposed` in `docs/adr/`,
explain why it's needed, and wait for approval. Do not implement "temporarily" or "behind a flag"
while the ADR is pending.

If you find existing code that contradicts an accepted ADR, report it. Do not quietly "fix" the
code or the ADR.

## 5. Documentation conventions

```
AGENTS.md                 process and rules (this file)
CLAUDE.md                 Claude Code pointer + Claude-only notes
docs/assessment-brief.md  the brief, verbatim; never edited except to fix transcription
docs/design/              requirements, capacity, HLD, detailed design (Phase 1+)
docs/plan/                Phase 4 tickets (index + one file per ticket)
docs/adr/                 Architecture Decision Records; see docs/adr/README.md
docs/tooling.md           tools and MCP servers: assessment and policy
docs/ai-collaboration.md  living log of AI collaboration and human decisions
```

- **Format:** Markdown. Diagrams in Mermaid, kept in the doc they explain.
- **ADRs:** `docs/adr/NNNN-kebab-case-title.md`, from [`docs/adr/0000-template.md`](docs/adr/0000-template.md).
  Status lifecycle: `Proposed → Accepted → (Superseded by NNNN | Deprecated)`. An accepted ADR is
  never rewritten. Change a decision with a new ADR that supersedes the old one.
- **Dates:** ISO 8601 (`YYYY-MM-DD`).
- **Assumptions:** recorded where they're made, each with a status
  (`open` / `confirmed` / `rejected`). There is a single decider, so no owner field.
- **No duplication:** if a fact already lives in a design doc or ADR, link to it.

## 6. Code quality and testing expectations

These rules are stack-agnostic. Stack-specific rules will go in dedicated skills (see §10) once
the relevant ADRs are accepted.

- Every behaviour change ships with tests that would fail without it.
- Tests are **run**, and the actual result is reported (§8). Never skip or disable a test unless
  the reason is logged and the human has agreed.
- Code passes the project's formatter, linter, and build with no new warnings. (Tooling is chosen
  in Phase 2.)
- Handle errors explicitly. Never swallow an exception silently. Failures that users can see
  return clear, non-leaky messages.
- Correctness under concurrency is part of correctness. Two requests competing for the same
  resource is the central risk in this domain.
- Names, structure, and comments explain *why*, not *what*. No dead code, no commented-out code.
- No secrets, credentials, or personal data in code, tests, fixtures, or logs.

## 7. AI verification responsibilities

AI agents working in this repo must:

1. **Run before claiming.** Build, test, or execute before saying something works. If you can't
   run it, say so.
2. **Never fabricate.** Don't invent command output, test results, file contents, API signatures,
   or citations.
3. **Verify external APIs** against official documentation, not memory. Use Microsoft Learn MCP
   once a .NET stack is approved (see `docs/tooling.md`).
4. **Get independent review.** Before an implementation increment is presented as done, review it
   with `project-code-review`, preferably in a fresh subagent that sees only the code and the
   requirements, not the author's reasoning.
5. **Stay in scope.** Do only what was asked. Propose extra improvements; don't make them.
6. **Surface uncertainty.** If a requirement is ambiguous, ask or record an assumption (§5).
   Don't guess silently.

## 8. Reporting: assumptions, risks, and verification

Every substantive deliverable (design doc, ADR, implementation increment, review) ends with:

```markdown
### Assumptions
- <assumption> — status: open|confirmed|rejected

### Risks
- <risk> — likelihood/impact, mitigation

### Verification
- Ran: `<exact command>` → <actual result: pass/fail counts, key output>
- Not verified: <what> — <why>, <how it could be verified>
```

Report results exactly as observed, including failures and partial runs. A verification section
that says "all good" without commands and output does not count.

## 9. Secrets and tooling

- Never commit credentials, tokens, connection strings with passwords, certificates, or private keys.
- Supply secrets through environment variables, a platform secret store, or the OS keychain.
  `.gitignore` excludes `.env*`, key and certificate files, and `.claude/settings.local.json`.
- MCP servers and dev tools follow the policy in [`docs/tooling.md`](docs/tooling.md). Adding one
  needs approval (§3) and an entry in that file.

## 10. Skills and continuous refinement

**Current skills** (Claude Code discovers them automatically; other agents read the files directly):

| Skill | Path | Use for |
|-------|------|---------|
| `project-system-design` | `.claude/skills/project-system-design/SKILL.md` | Requirements analysis, capacity estimation, architecture design, trade-off evaluation |
| `project-code-review` | `.claude/skills/project-code-review/SKILL.md` | Independent review: correctness, maintainability, security, reliability, verification |

They carry a `project-` prefix so they don't collide with Claude Code's built-in `/code-review`
or the plugin skill `engineering:system-design`.

**Planned skills.** Each is added only after the decisions it depends on are approved:

| Skill | Prerequisite |
|-------|--------------|
| `database-design` | Accepted ADR choosing the datastore |
| `dotnet-development` | Accepted ADR choosing .NET and the app architecture |
| `testing` | Accepted ADR (or design section) defining the test strategy and tooling |

Don't put framework-specific or database-specific rules in this file or in the existing skills
before then.

**Keeping this file and the skills current:**

- Update them when an ADR is accepted, a convention is agreed, or a lesson learned changes how we
  work.
- Every change to this file or a skill is approved (§3) and logged in `docs/ai-collaboration.md`
  with the reason.
- Keep them about process and rules. Design content belongs in `docs/design/` and `docs/adr/`.

**Collaboration log.** Update [`docs/ai-collaboration.md`](docs/ai-collaboration.md) *as work
happens*: significant prompts and recommendations, human decisions, rejected or corrected AI
suggestions, verification results, and lessons learned. Don't reconstruct it at the end.
