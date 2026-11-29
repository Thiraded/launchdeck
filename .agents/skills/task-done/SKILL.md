---
name: task-done
description: Audit affected documentation and finish the assigned GitHub Issue task with fresh evidence.
---

# Finish the assigned Task

Inspect the issue and owned diff. Apply its checks from `docs/WORKFLOW.md` and `docs/VERIFICATION.md`; do not treat another owner's work as part of this closure.
For changed contracts/authority/transport, update the affected boundary/API documentation and consumers; for changed UI behavior, update affected UI/component docs. Update `> Last Updated: YYYY-MM-DD` on every modified doc. Search `docs/README.md` for the missing topic only. Avoid creating another status register.
Record dated results, checks not run, honest caveats, and remaining acceptance in the issue (`node scripts/task.mjs note ID --text "..."`). `done ID` and `check` follow only when user acceptance passes; otherwise keep the pending state with next action. Commit/deploy only when the user requests that action.
