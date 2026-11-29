---
name: task-router
description: Route a declared work request to the smallest Task workflow (create / read / oae / done).
---

# Route Task work

Honor a user's explicit route/skill when it fits the requested scope. Use `docs/WORKFLOW.md` for FAST/MID/FULL criteria and promote only when its risks require it.
- New scope/planning: `task-create` (produces an execution-ready English handoff ticket from creation via `--body-file`).
- Assigned issue: `task-read`.
- Bounded solo implementation or micro-change: `task-oae`.
- Documentation impact/closure: `task-done`.

Record scope/checks once in the GitHub Issue; avoid chained skill loads that restate the same workflow. Multi-agent work requires explicit user/team invocation.
