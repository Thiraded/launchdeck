---
name: task-read
description: Execute, resume or review an assigned GitHub Issue task with focused validation (docs/WORKFLOW.md).
---

# Execute a Task

Read `AGENTS.md` once and `node scripts/task.mjs context ID`. The 12,000-byte default contains only the issue; read the full issue when truncation is flagged (`node scripts/task.mjs show ID` or increase `--max-bytes`). Search/read source slices as needed.
Tickets carry an execution-ready handoff spec: follow `Implementation Plan & Decisions` within `Scope & Boundaries`, and stop/escalate immediately if any condition in `Pitfalls & Re-plan Triggers` is hit instead of improvising.
Inspection requests remain read-only. For implementation, check open owners and Git changes, `start ID`, edit within `files_areas`, then `validate ID`.
Apply the changed-surface checks in `docs/WORKFLOW.md` and `docs/VERIFICATION.md`. Keep fresh dated evidence, blockers, and next action in the same issue; open canonical docs only when affected behavior needs explanation.
Finish the authorized scope. Mark `DONE` only after user acceptance; commits/deployment need a user request. Never change another issue's owner/status as a side effect.
