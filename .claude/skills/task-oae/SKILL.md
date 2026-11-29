---
name: task-oae
description: Execute a bounded Task solo through implementation and validation; also the entry for micro-changes (short FAST issue).
---

# Solo Task execution

Follow `docs/WORKFLOW.md` once: create/reuse an execution-ready handoff GitHub Issue (`node scripts/task.mjs create --files ... --body-file ...`), set owner/files/acceptance/pitfalls/checks, `start`, implement, `validate`, and record dated evidence.
One agent is enough for FAST/MID work. Promote the route if shared contracts, persistence, auth, or runtime boundaries are affected; add the relevant decisions/checks, not a mandatory team.
Micro-changes use a concise FAST handoff issue (still including exact `files_areas`, `Pitfalls & Re-plan Triggers`, and the smallest relevant check); no separate quest/context/no-task report.
Update affected canonical docs and their `Last Updated` dates. `DONE` requires user acceptance; a skipped human/runtime gate remains pending. No automatic commit or deployment.
