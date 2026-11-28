---
name: project-system-design
description: Use for requirements analysis, capacity estimation, architecture design, or trade-off evaluation in this repository. That means turning the brief into requirements, estimating load and storage, designing components and flows, comparing options, or drafting ADRs. Use it instead of generic system-design skills, because it enforces this repo's approval gates and reporting format.
---

# Project System Design

Produces design artifacts a human can approve. It **proposes** and never decides: every
significant choice ends as a `Proposed` ADR or an open question, not a fait accompli.

Read `AGENTS.md` §1 (scope), §3 (gates), §4 (what counts as architectural), and §8 (reporting)
before starting.

## Rules

- **Technology-neutral until approved.** Don't name a framework, database, cloud service, or
  library as *the* choice. Present candidates inside a trade-off (step 4), and leave the choice
  to an ADR.
- **The brief is the only hard requirement.** Anything not in `docs/assessment-brief.md` or
  confirmed by the human is an *assumption*. Label it as one.
- **Ask early, one question at a time.** If an unanswered question would change the design, ask
  it before building on it.
- **Stop at gates.** After each artifact, present it and wait for approval before starting the
  next phase.

## Workflow

### 1. Requirements analysis → `docs/design/requirements.md`

- **Functional requirements:** numbered (`FR-1`…), each traceable to the brief or to a human
  decision. Write acceptance criteria as concrete, testable examples, including edge cases
  (boundaries, overlaps, empty or invalid input).
- **Non-functional requirements:** numbered (`NFR-1`…) and measurable where possible. Cover
  latency, throughput, availability, consistency, durability, security and privacy,
  observability, and operability. If the human hasn't set a target, propose one and mark it as an
  assumption.
- **Domain model (conceptual):** entities, relationships, and invariants, in words or a Mermaid
  ER diagram. No storage detail.
- **Constraints and out of scope:** what is deliberately excluded, and why.
- **Assumptions and open questions:** a table with columns ID, statement, owner, status, and
  impact if wrong.

### 2. Capacity estimation → `docs/design/capacity.md`

Back-of-envelope, with every input stated and labelled as given or assumed:

- **Inputs:** e.g. number of dealerships, bays and technicians per dealership, bookings per day,
  peak factor, read/write ratio, retention.
- **Derived figures:** average and peak requests per second (reads and writes separately), storage
  per record × volume × retention, bandwidth, hot working set.
- **Show the formulas.** Round sensibly and keep units throughout.
- **Sanity check:** compare against a known reference point. Does this fit on one modest machine?
- **Sensitivity:** which assumption, if off by 10×, would change the architecture?
- **Conclusion:** what the numbers do and don't justify. Often the answer is "a simple design is
  enough", and that's a valid result.

### 3. Architecture → `docs/design/architecture.md`

- **Context:** actors and external systems (Mermaid C4-style or flowchart).
- **Containers and components:** responsibilities, boundaries, data ownership.
- **Key flows:** a sequence diagram for each critical path, including failure paths.
- **API sketch:** operations, inputs and outputs, error cases, and idempotency. Use a
  protocol-neutral description until the protocol is decided.
- **Consistency and concurrency:** how invariants hold when requests compete for the same
  resource. State the guarantee, then the mechanism options.
- **Failure modes:** what fails, how it's detected, and what the user sees.
- **Observability:** what you'd need to see to debug a failed booking in production.

### 4. Trade-off evaluation

For each significant decision:

1. State the decision and the forces behind it (which requirements it serves).
2. List **at least two real options**. "Do nothing" or "simplest thing" is often a real option.
3. Compare them in a criteria table. Criteria come from the NFRs, plus complexity, operability,
   reversibility, and fit with assessment scope.
4. Recommend one, and explain why the others lose.
5. Note the cost of being wrong and how hard it would be to reverse.

Record the decision as an ADR from `docs/adr/0000-template.md`, with status `Proposed`.

### 5. Hand-off

Present the artifact with a short summary of the key decisions and open questions. End with the
`AGENTS.md` §8 block (assumptions, risks, verification). In a design phase, "verification" means
the checks you actually did: brief traced to the FRs, arithmetic rechecked, every FR covered by a
flow, and so on. Then **stop and wait for approval.** Log the outcome in
`docs/ai-collaboration.md`.

## Quality bar

- Every FR traces to the brief or to a logged human decision.
- Every NFR target has an owner (human-confirmed or assumed).
- Every component exists because a requirement needs it.
- Every ADR has at least two options and an honest downside for the chosen one.
- Nothing in the design doc duplicates an ADR. Link to the ADR instead.
