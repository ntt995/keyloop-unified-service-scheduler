# CLAUDE.md

All project rules live in `AGENTS.md`. This file only imports them and adds notes specific to
Claude Code. Do not restate rules from `AGENTS.md` here.

@AGENTS.md

## Claude Code specifics

- **Project skills:** `project-system-design` and `project-code-review` in `.claude/skills/`.
  Prefer them over the similarly named built-in `/code-review` and plugin
  `engineering:system-design`. The project skills encode this repo's gates and reporting format.
- **Independent review:** run `project-code-review` in a fresh subagent (Agent tool) with only the
  diff, the relevant requirements, and the relevant ADRs. Don't include your own reasoning.
- **Plan mode:** use it for any work that touches §4 of `AGENTS.md` (architectural changes).
- **Local settings:** personal permissions go in `.claude/settings.local.json`, which is
  git-ignored. Shared settings go in `.claude/settings.json`, which must never contain secrets.
