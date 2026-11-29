# Verification & Slop-Prevention Protocol

> Last Updated: 2026-11-29

## 1. The Upside-Down Pyramid of Verification

Invest effort from top to bottom — never treat a longer prompt rule as a substitute for a failing automated check:

1. **Deterministic Enforcement (Widest — Invest Most Here):** Compilers, typecheckers, linters, schema/guardrail checks, and automated integration/E2E tests (`dotnet test` for v2; guarded `unittest` for legacy Python). When something fails here, delivery is blocked deterministically.
2. **Evidence-Based Review (Middle):** Show pasted tool outputs, real process/port outputs, UI screenshots, and CI/release asset verification rather than verbal claims.
3. **Minimal Rules Files (Narrowest — Use Sparingly):** Keep `AGENTS.md` concise and focused on boundaries requiring human judgment.

> **Core Rule:** Every time an issue has to be fixed or corrected more than once, turn that fix into an automated check in `scripts/` instead of adding more prose rules.

---

## 2. Project Feature Map

Keep feature boundaries clear so changes do not guess locations or break sibling surfaces:

| Feature Area | Source & Runtime Boundaries |
| --- | --- |
| **v2 Core / Task Engine** | `src/LaunchDeck.Core/` (Job Objects, IOCP, direct process launch, `GetExtendedTcpTable` port scanner & safe port killer, log ring buffer) |
| **v2 UI / Design System** | `src/LaunchDeck.UI/` (`DesignSystem.xaml`, `DeckPanelWindow`, `FlowCoordinator`, Floating Launcher, Speed Dial, Works Dashboard, Localhost Manager, Away Note, Quick Jump, Log Viewer) |
| **v2 Tests** | `src/LaunchDeck.Tests/` (`dotnet test`) |
| **Legacy Python Reference** | `launchdeck_core.py`, `deck/core/`, `deck/ui/`, `launchdeck_tray.py`, `launchdeck-helper/`, `test_*.py` |
| **Task & Docs Tooling** | `scripts/task.mjs`, `scripts/sync-skills.mjs`, `.agents/skills/`, `Docs/` |

---

## 3. Live-Machine Test Policy (Binding)

- **NEVER run `test_launchdeck_core.py` (or any process-spawning test that mirrors production tokens/paths) on a live user machine without explicit confirmation AND no live works running.**
- Process-spawning Job Object tests must spawn only isolated child processes inside a per-run test job namespace (e.g., `Local\launchdeck-test-<pid>-*`) and kill strictly by verified job membership (`IsProcessInJob`), never by loose token match.
- Prefer `dry_run` (read-only PID lists) + synthetic hidden scratch PIDs you own (exact PID, verify death, then idempotency on the dead PID).
- New-window/console tests: hidden or message-only windows only — never flash a visible console window on the user's screen.
- Decoding: every subprocess capture uses UTF-8 (`encoding="utf-8", errors="replace"`) so Thai characters in process command lines or paths never crash scans.
- Delete scratch test files only after a verified pass, never chained with the run itself.

---

## 4. Mandatory Verification & Evidence by Changed Surface

Run and report verbatim outputs before claiming completion:

1. **Application / Library Code Changed:**
   - Run `dotnet test` (plus `dotnet build` / surface-specific unit or integration suites).
   - For legacy Python edits (if any): run the guarded safe suite (`test_kill_safety`, `test_tray_foundation`, `test_ui_smoke`).
2. **UI / Visual Surfaces Changed:**
   - Run automated UI/style guardrails if configured.
   - Capture live UI inspection/screenshots after the final edit (covering DPI scaling and active/hover states).
   - Verify **Manual smoke on Windows**: floating launcher, drag repositioning, Speed Dial continuity (`FlowCoordinator`), `Alt+W` hotkey toggle, and Start/Stop of a real work.
3. **API / Contract / Auth / Persistence Changed:**
   - Run affected consumer/contract tests and verify backward compatibility or migration behavior (`works.json`, manifest schema).
4. **CI / Release Changed:**
   - Verify workflow runs (`gh run list`) and release assets (`gh release view <tag>`) after publishing.
5. **Documentation Changed (`Docs/`, `AGENTS.md`, `README.md`):**
   - Verify `Last Updated` dates are current, links resolve, and no outdated symbols remain in AI-facing docs.
   - Verify skill sync: `node scripts/sync-skills.mjs --check` outputs `PASS`.
6. **Honest Caveat Reporting:**
   - Explicitly list every path, OS target, or live server/process environment that was **not** tested after the final edit. Never extrapolate a partial pass as a full pass.

---

## 5. Required Handoff Format: Audit Trail, Visual Proof & Independent Verification

A "done" report without reproducible proof and an audit trail is incomplete. Every task handoff MUST include all 4 blocks below:

### A. Audit Trail of Changes
1. **Changed Files & Symbols Table:** List every modified/created/deleted file with a clickable link, modified function/component names, and the *reason* for each change.
2. **Diff Verification Command:** Provide the exact `git diff --stat` / `git status --short` command for the changed files.

### B. Visual & Screenshot Evidence
- Required whenever a task touches visible UI, theme XAML, or layout behavior:
  - Save screenshots under `Docs/evidence/<issue-or-topic>/` (or reference verified runtime captures).
  - Under each screenshot, explicitly state:
    1. **What it shows** (exact screen/state visible).
    2. **Where the capture came from** (real app screen after the final edit — never an old screenshot).
    3. **How to re-capture it** (exact click/hotkey path).

### C. Independent Verification Steps
Give the user a **1–3 minute copy-paste / click checklist** to spot-check every claim directly:
- **Re-run Commands:** Exact shell commands (`dotnet test`, `git diff <file>`).
- **Live Spot-Check Steps:** Step-by-step clicks/hotkeys to inspect the change.
- **Source Links:** Clickable links/timestamps when citing documentation or external specs.

### D. Copy-Ready Final Report Structure

```markdown
### 1. Audit Trail
- `<file>` (`<symbol>`) — <what changed & why>

### 2. Evidence & Visual Proof
- Command outputs (run AFTER the final edit): `<exact command>` -> `<pass/fail counts>`
- Visual captures: `<screenshot link or runtime proof>` — <what it proves>

### 3. Independent Verification
1. Re-run checks: `<exact command>`
2. Inspect diff: `git diff -- <files>`
3. Live spot-check: <1-2-3 click/hotkey steps>

### 4. Honest Caveats
- <explicit list of untested OS, scaling, or live process paths>
```
