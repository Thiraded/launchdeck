# LaunchDeck Documentation

> Last Updated: 2026-11-29

Read [AGENTS.md](../AGENTS.md) once and the assigned GitHub Issue. Use one row below when you need a reference; load only the specific file your task touches.

| Change / Topic | Reference |
| --- | --- |
| Task ownership, ticket template, handoff, checks | [Workflow](WORKFLOW.md); `node scripts/task.mjs list` |
| Verification protocol & live-machine test policy | [Verification protocol](verification.md); `dotnet test` |
| v2 tech stack decision (C# .NET + WPF vs Avalonia vs Tauri) | [ADR-001: Tech Stack & v2 Architecture](ADR-001-tech-stack.md) |
| Kill safety, DOWN-ONLY, protected PIDs, NEVER-seed | [Kill Safety](kill-safety.md) |
| Standing constraints & core requirements | [Requirements](requirements.md) |
| Legacy architecture, tokens, detection, launch | [Architecture](architecture.md), [Bat Template](bat-template.md), [Windows](windows.md), [Tray](tray.md), [Helper](launchdeck-helper.md) |
| Legacy status & remaining backlog (pre-v2 reference) | [Status](status.md), [Plan](plan.md) |
| Retired specs / historical context | [History Index](history/README.md), [Legacy History](history.md) |

## Documentation Standards
- **English-only**: Write all engineering and AI-consumed documentation in English.
- **Dated**: Maintain `> Last Updated: YYYY-MM-DD` at the top of every doc.
- **Kept current**: Update affected documentation and its `Last Updated` date in the same task whenever behavior, contracts, or boundaries change.
- **Single work register**: GitHub Issues (`node scripts/task.mjs`) is the sole task register; `docs/tasks/` is retired. Live source files and fresh checks define current behavior.
