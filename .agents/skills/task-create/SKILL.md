---
name: task-create
description: Create a scoped GitHub Issue task for new work or an authorized scope change (docs/WORKFLOW.md).
---

# Create a Task

Read `AGENTS.md` and `docs/WORKFLOW.md` once. Inspect open Tasks and Git changes (`git status --short`, `node scripts/task.mjs list`) and reuse the assigned issue when it matches.
Author every new ticket from creation as an **execution-ready English handoff specification** via `node scripts/task.mjs create --system SYSTEM --title TITLE --route FAST|MID|FULL --files a,b --body-file PATH` so another engineer or AI agent can execute cold without re-researching.
Every ticket must include concrete `files_areas` (never `exact/path/to/change` or vague boilerplate) and all required sections:
- `## Context & Problem` (current behavior with `file:line` references, desired behavior, references)
- `## Scope & Boundaries` (`### In Scope` and `### Out of Scope`)
- `## Implementation Plan & Decisions` (ordered steps naming exact files, functions/symbols, and trade-offs)
- `## Pitfalls & Re-plan Triggers` (known gotchas + explicit `Re-plan / Escalate if:` conditions)
- `## Acceptance Criteria` (`- [ ]` observable checkboxes)
- `## Verification Plan` (exact commands + expected pass outputs + live/UI checks)
- `## Handoff & Evidence` (to be populated via `node scripts/task.mjs note ID --text "..."`)
One owner handles ordinary work. A team is used only when the user requests it or explicitly invokes the team workflow. Planning-only requests stop at the scoped issue; implementation requests continue to execution.
