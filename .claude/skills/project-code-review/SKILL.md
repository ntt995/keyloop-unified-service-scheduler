---
name: project-code-review
description: Use to independently review code changes in this repository before an increment is presented as done, or when asked to review a diff, branch, or PR. Checks correctness, maintainability, security, reliability, test quality, and conformance to accepted ADRs, and re-runs verification itself. Use it instead of the built-in /code-review, because it enforces this repo's ADR conformance and reporting format.
---

# Project Code Review

An **independent** review. The reviewer works from the code, the requirements, and the accepted
ADRs, not from the author's description of what the code does.

## Independence rules

- Prefer running in a **fresh subagent**. Give it the diff or branch, the relevant FRs and NFRs
  (`docs/design/`), and the relevant accepted ADRs (`docs/adr/`). Don't give it the author's
  reasoning or claims.
- **Re-run verification yourself**: build, tests, linters. Never repeat the author's reported
  results as your own.
- A claim in a PR description or commit message is a *hypothesis* until you've checked it.
- If you couldn't run something, say so in the verification section. Don't infer the result.

## Inputs

1. The change: a diff (`git diff <base>...HEAD`), a branch, or a list of files.
2. The requirements and acceptance criteria it claims to satisfy.
3. Accepted ADRs and `AGENTS.md`.

If any of these is missing, ask for it, or review with what's available and state the gap.

## Review dimensions

Work through each one. Skip a dimension only if it truly doesn't apply, and say why.

### Correctness
- Does the change satisfy the stated acceptance criteria, including edge cases (boundaries,
  overlapping intervals, empty or invalid input, time-zone and clock issues)?
- Do domain invariants hold on every path, including error paths?
- **Concurrency:** what happens when two requests race for the same resource? Look for
  check-then-act gaps, missing atomicity, lost updates, and ordering assumptions.
- Are there off-by-one errors, null or absent values, overflow, or precision problems?

### Maintainability
- Clear names, cohesive units, no duplication of logic or knowledge.
- Is the complexity proportionate to the requirement (YAGNI)?
- No dead code, no commented-out code, and comments explain *why*.
- Consistent with existing conventions and with skills accepted for the stack.

### Security
- Is input validated at trust boundaries?
- Injection risks: query, command, template, log.
- AuthN/AuthZ: can a caller act on resources they don't own?
- No secrets, credentials, or personal data in code, tests, fixtures, or logs.
- Error messages don't leak internals.
- New dependencies are justified, maintained, and approved (`AGENTS.md` §3).

### Reliability
- Errors are handled explicitly and never swallowed silently.
- Timeouts, retries, and idempotency on external or remote calls.
- Resources are released: connections, handles, transactions.
- Partial failure leaves consistent state.
- Logging and diagnostics are enough to debug a failure.

### Tests
- Would the tests fail if the behaviour broke? Look for meaningful assertions, not just
  "no exception thrown".
- Are the edge cases and concurrency scenarios above covered?
- Are the tests deterministic: no sleeps, shared state, or reliance on wall-clock time or order?
- No tests skipped or disabled without a logged reason.

### Architecture conformance
- Does the change match the accepted ADRs and the approved design?
- Any architectural change without an accepted ADR (`AGENTS.md` §4) is a **blocking** finding,
  regardless of quality.

## Output format

```markdown
## Review: <scope reviewed>

### Findings
1. **[blocking|should-fix|nit] <short title>** — `path/to/file:line`
   - Problem: <what is wrong>
   - Failure scenario: <concrete input/state → wrong outcome>
   - Evidence: <code excerpt, test output, or reasoning>
   - Suggested fix: <brief>

### Verification (performed by reviewer)
- Ran: `<exact command>` → <actual result>
- Not run: <what> — <why>

### Assumptions / Risks
- ...

### Verdict
APPROVE | APPROVE WITH CHANGES | REQUEST CHANGES — <one-line reason>
```

**Severity:**

- **blocking:** incorrect behaviour, a security issue, data loss or corruption, an unapproved
  architectural change, or failing or missing tests for changed behaviour.
- **should-fix:** a maintainability or reliability problem likely to cause trouble soon.
- **nit:** style or minor clarity.

Rank findings with the most severe first. Only report what you can support with evidence. Don't
pad the list.

## After the review

- Record significant findings and how they were resolved (fixed, rejected with a reason, or
  deferred) in `docs/ai-collaboration.md`.
- If a finding exposes a recurring problem, propose an update to `AGENTS.md` or the relevant skill
  (that update needs approval).
