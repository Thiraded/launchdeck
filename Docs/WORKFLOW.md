# Task Workflow (GitHub Issues)

> Last Updated: 2026-11-29

GitHub Issues of this repository are the sole work register (`docs/tasks/` is retired). `node scripts/task.mjs` wraps `gh` (requires `gh auth login` with `repo` scope) and enforces ownership, `files_areas` overlap checks, and status labels.

## Lifecycle

1. **Inspect**: Run `git status --short` and `node scripts/task.mjs list` (open issues only). Read overlapping issues before editing; preserve other owners' work and uncommitted changes.
2. **Scope / Create**: Reuse the assigned issue or run `node scripts/task.mjs create --system SYSTEM --title TITLE --route FAST|MID|FULL --files a,b --body-file PATH`. Author every new ticket from creation as an execution-ready English handoff spec (never vague boilerplate or placeholder `exact/path/to/change`). Record `owner`, `created` date, exact `files_areas` (in `task-meta`), exclusions, concrete implementation steps, pitfalls & re-plan triggers, acceptance criteria, and focused checks. Questions or read-only reviews need no issue.
3. **Execute & Validate**: `start ID [--owner NAME]` → implement → `validate ID` → record dated evidence with `note ID --text "..."` (one comment per check run). Update the issue body whenever scope changes. One executor handles ordinary work unless the user requests a team.
4. **Review, Follow-up & Closure**:
   - Close as `done ID` only when all acceptance criteria pass and user acceptance is confirmed. Otherwise keep `VALIDATION`, `REVIEW`, or `BLOCKED` with an explicit next action.
   - When the user reviews completed work and requests fixes or follow-up edits, continue in the **same** Task ID (reopen with `restore ID` if closed; never create a duplicate task).
   - **Commit rule (when committing on user request)**: **1 Task = 1 Commit**. Reference `Closes #N` in the commit message and keep commits scoped to a single task unless instructed otherwise.

## Routes

| Route | Scope | Validation |
| --- | --- | --- |
| `FAST` | Isolated reversible edit | Smallest relevant check + diff review |
| `MID` | Bounded work with shared consumers | Focused affected-consumer checks + diff review |
| `FULL` | Authority, persistence, auth, contracts, core runtime, or broad integration | Record architecture decisions and affected consumers; run full integration/runtime checks |

## Ticket & Handoff Standard

Every new or updated ticket must be written in **English** from creation as an execution-ready handoff specification so another engineer or AI agent can execute cold without re-researching:

1. **`task-meta` block**: `series`, `owner`, `route`, `created` (`YYYY-MM-DD`), and exact concrete `files_areas` (no `exact/path/to/change` placeholder).
2. **`## Context & Problem`**: Why the change is needed, current behavior with exact `file:line` references, desired behavior, and relevant references.
3. **`## Scope & Boundaries`**: Explicit `### In Scope` and `### Out of Scope` bullets so boundaries stay crisp.
4. **`## Implementation Plan & Decisions`**: Ordered implementation steps naming exact files, functions/symbols, concrete edits, affected consumers/contracts, and key design trade-offs (required detail for `MID`/`FULL`).
5. **`## Pitfalls & Re-plan Triggers`**: Known gotchas, invariants, edge cases, and an explicit `Re-plan / Escalate if:` list telling the executor when to stop and escalate instead of improvising.
6. **`## Acceptance Criteria`**: Observable, testable checkboxes (`- [ ] ...`).
7. **`## Verification Plan`**: Exact commands, expected pass outputs, and live/UI checks required before handoff.
8. **`## Handoff & Evidence`**: Populated via issue comments (`node scripts/task.mjs note ID --text "..."`) following Section 4 of [VERIFICATION.md](VERIFICATION.md):
   - Audit trail (changed files, symbols, rationale)
   - Fresh post-edit check results (pass/fail counts) and visual proof when UI changes
   - Independent verification steps for the user
   - Honest caveats (untested OS, DB, or live environments) and explicit next action

## Documentation Freshness Gate

Before moving any task to `REVIEW` or `DONE`:
- Update any affected file under `docs/` (or `AGENTS.md` / `README.md`) to match the implemented behavior.
- Update the `> Last Updated: YYYY-MM-DD` header on every modified doc.

## Mapping & CLI Reference

- **ID**: `<issue number>-<SYSTEM>` (label `sys:SYSTEM`); **status**: `status:ready|in-progress|blocked|validation|review|integration`; closed as completed = `DONE`; closed as not planned = `ARCHIVED`; **route**: `route:FAST|MID|FULL`.
- **Commands**: `list [--all]`, `show ID [--json]`, `board`, `check [--strict]`, `context ID [--file exact/path] [--max-bytes N]`, `init`, `create --system SYSTEM --title TITLE --route FAST|MID|FULL --files a,b --body-file PATH [--owner NAME] [--allow-incomplete]`, `edit ID --body-file PATH [--files a,b] [--title TITLE] [--allow-incomplete]`, `restore ID`, `start ID [--owner NAME] [--force]`, `validate ID`, `review ID`, `done ID`, `archive ID`, `note ID --text "..."`.
- `create --body-file` and `edit --body-file` enforce all 6 core handoff sections and concrete `files_areas` by default (`--allow-incomplete` escapes for exceptional stubs; `check --strict` treats missing handoff sections or placeholder paths as errors).
- `start` refuses when another active issue overlaps `files_areas` or is already in progress under another owner (`--force` overrides).

## Verification by Changed Surface

Follow [Verification protocol](VERIFICATION.md) (`dotnet test` and surface-specific checks). Keep repeatable checks in `scripts/` rather than prose.
