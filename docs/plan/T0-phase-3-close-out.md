# T0 — Phase 3 close-out (docs only, human gate)

- **Status:** Done (2026-11-29) · **Depends on:** — · **Touches:** `docs/`, `AGENTS.md`, `.claude/skills/` (proposals only)
- **Design refs:** AGENTS.md §3, §5, §10; ADR [0008](../adr/0008-openapi-document-generation.md),
  [0009](../adr/0009-test-strategy.md); [`code-layout.md`](../design/code-layout.md);
  [`api-contract.md`](../design/api-contract.md)

## Goal and why

Phase 4 can't start until the decisions it builds on are approved (AGENTS.md §3). This ticket closes
the remaining Phase 3 items so that every later ticket names approved projects, packages and
commands.

## Scope

**In:**
- Human review of ADR 0009 (Proposed), `code-layout.md` (Proposed), `api-contract.md` (Proposed),
  and this plan.
- Status sync after each approval:
  - ADR 0009 status set to `Accepted`;
  - ADR index (`docs/adr/README.md`) rows for 0008 and 0009 updated;
  - `docs/tooling.md` "Approved libraries" gets the OpenAPI packages (ADR 0008) and the test
    packages (ADR 0009);
  - the status lines of `code-layout.md` and `api-contract.md` updated.
- ADR 0008: its file says `Accepted` but the index says `Proposed` and no approval is logged. The
  human confirms the acceptance, which is then logged. This is not assumed.
- AGENTS.md §5 tree gets one line: `docs/plan/  Phase 4 tickets (index + one file per ticket)`.
- Collaboration log: approval rows and the Phase 3 → Phase 4 transition.

**Proposed, each approved separately** (AGENTS.md §10). They don't block T1:
- `dotnet-development` skill: Minimal APIs, the `TimeProvider` rule, the code-layout references,
  and the ADR 0008 note.
- `database-design` skill: data-model conventions and ADR 0007 rules.
- `testing` skill: ADR 0009 conventions.
- A lock-protocol checklist in `project-code-review`, from the ADR 0005 and 0007 follow-ups. It
  supports the review checks of V-21, which T4 owns (see the
  [traceability table](README.md#4-traceability-every-test-the-design-names--exactly-one-owning-ticket)).

- Contract clarifications for the human to confirm with the `api-contract.md` approval (proposed in
  T6 as AI calls):
  - a duplicate JSON property → `400 INVALID_JSON`;
  - a `null` field → `REQUIRED`;
  - `UNKNOWN_PROPERTY` keeps its catalogue position, and entries inside it follow body order;
  - a 16 KB request-size limit with the framework `413`.

  All four were accepted on 2026-11-29 and added to the contract (§1, §2.2, §5.1).

**Out:** any code.

## Workflow

```mermaid
flowchart TD
  A[Human reviews ADR 0009, code-layout, api-contract, plan] --> B{Approved?}
  B -- changes requested --> C[AI revises the doc; log the correction] --> A
  B -- yes --> D[Set statuses; update ADR index, tooling.md, AGENTS.md §5]
  D --> E[Log approvals + 'Phase 3 complete, Phase 4 opened']
  E --> F[T1 may start]
  D -. separately .-> G[Draft skills + review checklist] --> H{Approved?} --> I[Log]
```

## Acceptance criteria

1. **Given** ADR 0009 approved by the human, **when** T0 is done, **then** its status is
   `Accepted (2026-MM-DD)`, the ADR index lists 0009 as Accepted, and `docs/tooling.md` lists
   xunit.v3 4.0.3, Microsoft.AspNetCore.Mvc.Testing 10.0.15 and Testcontainers.PostgreSql 4.17.0 as
   approved. (AGENTS.md §3)
2. **Given** the human confirms ADR 0008's acceptance, **then** the index says Accepted,
   `tooling.md` lists both OpenAPI packages at 10.0.15, and the log has a dated approval row.
   (ADR 0008 follow-ups)
3. **Given** `code-layout.md` and `api-contract.md` approved, **then** their status lines say
   `Approved (date)`.
4. AGENTS.md §5 lists `docs/plan/`, and the change is logged with its reason (AGENTS.md §10).
5. The collaboration log has a row "Phase 3 complete; Phase 4 opened", decided by the human.
6. No document links to a missing file (link check below).

## Test cases

| ID | Check | Expected | Traces to |
|---|---|---|---|
| T0-01 | `grep -n "Status" docs/adr/0008-*.md docs/adr/0009-*.md` and the README index rows | Statuses agree in file and index | AC 1, 2 |
| T0-02 | `grep -n "xunit.v3\|Mvc.Testing\|Testcontainers\|AspNetCore.OpenApi\|ApiDescription.Server" docs/tooling.md` | Five rows, exact versions | AC 1, 2 |
| T0-03 | Relative-link check (script below) | `0 broken` | AC 6 |
| T0-04 | `grep -n "Phase 4" docs/ai-collaboration.md` | Approval rows present, with dates | AC 5 |

## How to test

```bash
# T0-03: every relative Markdown link in docs/ and the root files resolves
python3 - <<'EOF'
import re, pathlib
bad = 0
for p in list(pathlib.Path('docs').rglob('*.md')) + [pathlib.Path('AGENTS.md'), pathlib.Path('CLAUDE.md')]:
    for target in re.findall(r'\]\(([^)#\s]+)', p.read_text()):
        if target.startswith('http'): continue
        if not (p.parent / target).resolve().exists():
            bad += 1; print(f'{p}: {target}')
print(f'{bad} broken')
EOF
```

Manual check: read the ADR index and `tooling.md` side by side. Every Accepted ADR that adds a package
has its packages listed.

## Definition of done

- [ ] AC 1–6 hold; T0-01 to T0-04 run, with the output pasted into the log entry.
- [ ] Every approval is the human's own words, quoted or summarised in `docs/ai-collaboration.md`.
- [ ] AGENTS.md §8 report (Assumptions / Risks / Verification) in the log entry.
