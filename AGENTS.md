# LaunchDeck

> Last Updated: 2026-12-04

## Orientation & Documentation
- Read `AGENTS.md` and the assigned GitHub Issue first. Consult [Docs/README.md](Docs/README.md) as a topic router only when the path is unknown; read only the specific doc needed.
- Treat `Docs/history/` and `Docs/history.md` as historical evidence, not active instructions.
- Write all engineering and AI-consumed documentation in **English**, include `> Last Updated: YYYY-MM-DD` at the top, keep it concise and accurate to live code, and update affected docs in the same task whenever architecture, ownership, UI boundaries, APIs, or commands change.

## Work Register & Task Lifecycle
- GitHub Issues (`node scripts/task.mjs`) is the sole work register (`docs/tasks/` is retired).
- Before editing, run `git status --short` and `node scripts/task.mjs list`; respect other owners' `files_areas` and leave unrequested backlog items untouched.
- Read [Docs/WORKFLOW.md](Docs/WORKFLOW.md) once for new work. Every new ticket must be authored from creation as an execution-ready English handoff spec (`node scripts/task.mjs create --body-file ...`) with exact `file:line` context, ordered implementation steps (files & symbols), pitfalls & re-plan triggers, acceptance criteria, and verification plan. When the user reviews completed work and requests follow-up edits, continue inside the existing Task ID (reopen if closed; create no duplicate tasks) and close as `DONE` only after user acceptance is confirmed.

## Research & Skills
- Locate symbols with `rg` and read only needed line ranges; load skills on demand.
- Edit project skills only under `.agents/skills/`, then run `node scripts/sync-skills.mjs` (`.claude/skills/` is an auto-generated mirror).

## Verification & Safety
- Follow [Docs/verification.md](Docs/verification.md): run fresh surface checks (`dotnet test` for v2; guarded unit suite for legacy Python), report actual post-edit results and untested caveats honestly, and never reuse stale check outputs.
- Build for release, commit, or deploy only on explicit user request.
- Keep secrets, API keys, and private infrastructure IPs out of documentation and source files.

## Multi-Agent Teams
- One owner handles ordinary tasks; spawn extra agents only when the user explicitly requests a team workflow.

## Project Guardrails

### The One Rule (Live-Machine Safety)
Before ANY command touching the live machine, write out:
1. Exact PIDs / names / paths affected.
2. Whether any could be the user's own app.
3. Certainty it hits only the target — else STOP and narrow/ask.

Narrow + exact always; show kill lists before killing when in doubt. Full rules: [Docs/kill-safety.md](Docs/kill-safety.md).

### Kill Safety Constraints
- **DOWN-ONLY** for legacy kill: never walk up to ancestor processes; protected set = self + all ancestors; never kill `powershell*`; never use `taskkill /T` or `WINDOWTITLE`.
- **NEVER-seed GUI**: browsers and user desktop apps (`brave`, `chrome`, `msedge`, `firefox`, `opera`, `vivaldi`, `arc`, `explorer`, `discord`, `slack`, `teams`) must never be kill targets in either Job Object or legacy kill paths.
- Localhost port killer must block `PID <= 4`, self/ancestor PIDs, and protected/system processes.

### v2 Architecture Direction (`v2/dotnet-redesign`)
- **Stack**: C# (.NET 11 SDK) + WPF (`src/LaunchDeck.Core/`, `src/LaunchDeck.UI/`, `src/LaunchDeck.Tests/`) per [Docs/ADR-001-tech-stack.md](Docs/ADR-001-tech-stack.md).
- **UI Consistency & Flow**: Every floating panel inherits from `DeckPanelWindow` using shared `DesignSystem.xaml` tokens; `FlowCoordinator` keeps the Speed Dial open while switching panels.
- **Sticky Tasks (`StickyTasksPanel`, `PinnedNoteWindow`)**: Reintroduced in v2 as offline-first sticky tasks with draggable pinned countdown notes, timed reminders, and optional Google Tasks OAuth 2.0 sync (legacy `deck/ui/stickynote.py` and `sticky_notes.json` are not imported).
- **Legacy Python Reference**: `launchdeck_core.py`, `deck/core/`, `deck/ui/`, and `launchdeck-helper/` remain on disk strictly as reference until v2 reaches parity.
