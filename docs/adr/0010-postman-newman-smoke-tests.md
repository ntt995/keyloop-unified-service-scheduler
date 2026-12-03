# 0010. API smoke tests against the Compose stack: a Postman collection, run with Newman

- **Status:** Accepted (2026-11-30); decision 6 superseded by [0012](0012-smoke-test-dates-within-booking-horizon.md) (2026-12-03)
- **Date:** 2026-11-30
- **Deciders:** human; proposed by AI. The human chose "Postman + Newman" in planning
  (2026-11-30), **before** the dependency audit below was run
- **Related:** FR-1 to FR-5, NFR-1, NFR-8; [ADR 0006](0006-container-based-local-runtime.md),
  [ADR 0009](0009-test-strategy.md) (this ADR adds to it and changes none of its decisions);
  [`api-contract.md`](../design/api-contract.md); [`tooling.md`](../tooling.md)

## Context

The human wants to start the stack with `docker compose up` and then run the main test cases
against it, using Postman. The repo has no such scripts:
- The HTTP acceptance tests (`tests/Keyloop.Scheduler.Api.Tests`) run in process against a
  Testcontainers database (ADR 0009 decisions 2 and 3), not against the Compose stack.
- ADR 0009 considered black-box tests against the API container (C2) as the **API test host** and
  didn't choose them, because they can't control the clock and logs are hard to read. It keeps C2
  for the hand-off smoke check only.
- Postman and Newman are new tools, and Newman is a new dependency (AGENTS.md §3, §4).

Facts checked on 2026-11-30:
- **Newman:** latest version 6.2.3, Apache-2.0, Node ≥ 16 (`npm view newman`). The dev machine has
  Node 22.23.3.
- **Dependency tree:** a lockfile-only resolve of `newman@6.2.3` gives **148 packages**.
- **`npm audit` on that tree: 19 vulnerabilities (1 critical, 12 high, 6 moderate).** The critical
  one is in `handlebars`, which comes in through `postman-runtime`. Others shown include
  `node-forge`, `lodash`, `@faker-js/faker`, `flatted`, `underscore` and `qs`. The only fix
  `npm audit` offered in the output read was a downgrade to `newman@4.6.1`, a breaking change.
  The advisories weren't analysed one by one for whether Newman can reach them.

## Options considered

### Option A — Postman collection, run with Newman through `npx`
- Pros: one set of tests for the Postman app and the terminal; one command with an exit code.
- Cons: the vulnerable tree above runs on the developer's machine. Pinning `newman@6.2.3` pins
  only the top package; `npx` resolves the other 147 when it first fetches them.

### Option B — Postman collection, run only in the Postman app
- Pros: no npm packages. Same collection file as Option A.
- Cons: no one-command run and no exit code. Needs the Postman app, which this ADR doesn't verify.

### Option C — Shell script with `curl` and `jq`
- Pros: no new tool or npm package (`curl` and `jq` are already on the dev machine).
- Cons: doesn't meet the request to test with Postman; weaker, harder-to-read assertions.

## Comparison

| Criterion | A (Newman) | B (app only) | C (curl) |
|---|---|---|---|
| Meets "run scripts with Postman" | Yes, both ways | Yes, by hand | No |
| One command with an exit code (NFR-8) | Yes | No | Yes |
| New npm packages | 148 | 0 | 0 |
| Known vulnerabilities added | 19 reported | None from npm | None from npm |

## Decision

We choose **Option A**, limited as follows. The human accepted it after seeing the audit result.
If the exposure stops being acceptable, Option B uses the same collection file, and only the
script is dropped.

1. **Scope:** an optional smoke test against a locally running Compose stack. It is **not** part of
   `scripts/verify.sh` and doesn't replace any .NET test, T8 or T9. Where the two disagree,
   [`api-contract.md`](../design/api-contract.md) is the reference.
2. **Files:** the collection and a local environment file in `tests/api/postman/`; a runner,
   `scripts/api-smoke.sh`, which neither starts nor removes containers.
3. **Newman** is run as `npx --yes newman@6.2.3`. No `package.json` or lockfile is added, and
   nothing from npm goes into an image. Upgrades go through review.
4. **Only this repo's collection is run**, against a local or throwaway stack. No third-party
   collections or environment files, and no real credentials or personal data in either.
5. **No Postman account or cloud sync is needed:** the files are imported from disk.
6. **Clock:** the real API uses the real clock, so each run books random weeks far in the future.
   Reruns then need no database reset.

The AI's judgement, not a verified fact: with rule 4, the exposure is low, because Newman only
processes files from this repo and responses from the local API. That doesn't make the
vulnerabilities go away.

## Consequences

- Positive: the main acceptance cases can be checked against the real container images, roles and
  migrations, from a terminal or from the Postman app.
- Negative / accepted downsides:
  - A dependency tree with known vulnerabilities runs on the developer's machine.
  - The 147 transitive packages aren't pinned, so two machines can resolve different versions.
  - The first run needs network access to the npm registry.
  - Expected responses now exist in two places (.NET tests and the collection); a contract change
    must update both.
  - Only two vehicles are seeded, and the API picks the bay and technician. So AC-4 and AC-6 run
    as variants, and the AC-7 case is a smoke check, not proof (T8 is).
- Cost and difficulty of reversing: low. Delete `tests/api/` and `scripts/api-smoke.sh`, and
  remove the `tooling.md` rows.
- Follow-ups after acceptance: add Postman and Newman to `docs/tooling.md`; log the decision in
  `docs/ai-collaboration.md`.

## Verification

- `scripts/api-smoke.sh` exits 0 against a fresh `docker compose up`, and exits 0 again without a
  database reset.
- A deliberately wrong expected value makes it exit non-zero.
- With the stack stopped, it fails with a clear message.
- Review check: no secrets or real data in `tests/api/`.
- Checked on 2026-11-30:
  - `npm view newman version engines license`;
  - in a scratch folder, `npm install --package-lock-only --ignore-scripts` for `newman@6.2.3`,
    then `npm audit`.
- Not verified: that the Postman app imports and runs the collection; whether each advisory is
  reachable from Newman; Newman's behaviour with 50 simultaneous requests.
