# Tooling and MCP Servers

What's available, what's in use, and the policy for adding more. `AGENTS.md` §3 and §9 set the
approval and secrets rules. This file holds the assessment.

## Policy

1. **Add only when needed.** A tool or MCP server is introduced when a concrete task needs it,
   not in anticipation.
2. **Approval and record.** Before adding one, record its purpose, access requirements, security
   implications, and expected benefit below, and get human approval. Log the decision in
   `docs/ai-collaboration.md`.
3. **No secrets in the repo.** A project-scoped `.mcp.json` (if one is ever added) may reference
   environment variables (`${VAR}`) only, never literal tokens or passwords.
4. **Least privilege.** Prefer read-only access, local or dev-only targets, and narrowly scoped
   tokens.
5. **AI output from tools is still unverified.** Docs lookups and generated snippets still go
   through the verification rules in `AGENTS.md` §7.

## Local development tools (observed 2026-11-28)

| Tool | Version | Status | Notes |
|------|---------|--------|-------|
| git | 2.45.2 | In use | Repo initialised in Phase 0 |
| .NET SDK | 10.0.201 | Available, **not yet approved** | Use depends on the technology ADR |
| Docker | 29.9.3 | Available, **not yet approved** | Candidate for local datastore and integration tests, pending ADR |
| GitHub CLI (`gh`) | — | Not installed | Only needed if a GitHub remote is used |

## MCP servers: assessment

| MCP server | Purpose | Access requirements | Security implications | Expected benefit | Status |
|------------|---------|---------------------|-----------------------|------------------|--------|
| **Microsoft Learn** (`microsoft-docs` plugin, user-level) | Search and fetch official Microsoft/.NET docs and code samples | None; public, unauthenticated | Read-only. Sends search queries to Microsoft. Don't put project secrets or personal data in queries | Verifies .NET APIs and signatures against official docs, which reduces hallucinated APIs | Installed. **Use after the .NET ADR is accepted** |
| **GitHub** (`gh` CLI or GitHub MCP) | PRs, issues, CI status | Personal access token scoped to this repo, stored in the OS keychain or an env var | The token can write to the repo. Use fine-grained scope and never commit it | PR-based review flow and CI visibility | **Deferred**. Only if a remote is used |
| **Database MCP** (engine-specific) | Inspect schema and run read-only queries during development | Connection to a **local dev** database; read-only credentials via env var | Risk of data changes or leaks if pointed at a non-dev database. Read-only user, local only | Verifies migrations and query behaviour directly | 
## Change log

| Date | Change | Approved by |
|------|--------|-------------|
| 2026-11-28 | Initial assessment. No project-scoped MCP servers added | Pending Phase 0 review |
