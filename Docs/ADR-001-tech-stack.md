# ADR-001: LaunchDeck v2 Tech Stack & Unified OOP Architecture

> Last Updated: 2026-11-29
> Status: Accepted (Design & Planning Phase)
> Branch: `v2/dotnet-redesign`

## 1. Context

LaunchDeck v1 is built on Python stdlib + Tkinter (`deck/ui/`, `deck/core/`, ~9,560 lines across 43 files) plus a small Go helper (`launchdeck-helper.exe`, 266 lines). While v1 proved out Job Object isolation and floating desktop launcher workflows, continuing on Python/Tkinter imposes structural limits:

- **Boxy, inconsistent UI chrome:** Tkinter lacks native antialiasing and per-pixel alpha corners on Windows, forcing workarounds (`_TRANSPARENT = "#010101"`, `padx=1` frames, custom 507-line PNG rasterizer in `deck/ui/icons.py`).
- **Inconsistent patterns (non-OOP / fragmented feel):** `Works Dashboard` (`Dashboard` class), `Localhost Manager` (`open_localhost_manager` procedural function), `Away Note` (`open_away_prompt` + `AwayOverlay`), and `Quick Jump` were built with different helpers and layouts, producing visibly different look-and-feel across panels.
- **Broken navigation flow:** Clicking an action in `deck/ui/speeddial.py:113-115` immediately calls `self.close()` and binds `<FocusOut>` per window, collapsing the Speed Dial rail every time the user opens Works Dashboard or another tool.
- **Hardcoded Localhost Manager:** `deck/ui/localhost_mgr.py:11-63` scans only `COMMON_DEV_PORTS` via an IPv4-only `netstat -ano` regex, missing dynamically bound ports and IPv6 loopback listeners.
- **Task system redesign:** The core task lifecycle (`Docs/plan.md` items J1-J7, M1-M4, G1-G4, P4) is already slated for a clean redesign (IOCP Job Objects, direct `CreateProcess`, `Managed` vs `External` vs `Stopped` states, streaming log ring buffer).

## 2. Goal Criteria

LaunchDeck v2 must satisfy five non-negotiable requirements on Windows:

1. **Ultra-lightweight idle & multi-window footprint:** Low RAM usage even when multiple floating, transparent windows are open simultaneously.
2. **Smooth multi-window transparency & always-on-top:** Native per-pixel alpha, rounded corners, drop shadows, and Win32 `HWND_TOPMOST` without geometry clobbering.
3. **Native Thai typography & IME support:** Crisp Thai vowel/tone mark rendering and zero-glitch Thai keyboard IME inside inputs.
4. **Fast UI & Win32 iteration:** Rapid UI styling, animation, and Win32 P/Invoke (`Job Objects`, `IOCP`, `GetExtendedTcpTable`, `RegisterHotKey`) without fighting C++/Rust GUI windowing bugs.
5. **Single cohesive OOP design system:** Every popup/panel shares one base window class, one token sheet, and one continuous navigation coordinator.

## 3. Options Considered

| Criterion | C# (.NET 11) + WPF **(Chosen)** | C# (.NET 11) + Avalonia | Rust + Tauri v2 (WebView2) |
| --- | --- | --- | --- |
| **Idle & multi-window RAM** | **~35–65 MB total** across FAB + Speed Dial + Panels (shared CLR/MIL renderer) | ~45–80 MB total (Skia renderer) | **~150–300+ MB** (WebView2 per window or multi-surface overhead) |
| **Transparent borderless windows** | **First-class** (`AllowsTransparency="True"`, `WindowStyle="None"`, direct `WindowInteropHelper` HWND control) | Good (`TransparencyLevelHint`), but abstracts away Win32 HWND specifics | Supported, but multi-window transparent WebView2 instances are heavy and flicker-prone on show/hide |
| **Thai rendering & IME** | **Native DirectWrite + Windows IME** (zero setup, flawless tone marks) | Good (HarfBuzz/Skia), occasional IME positioning quirks in custom popups | Excellent (Chromium/DirectWrite), at WebView2 memory cost |
| **Win32 Interop (Job / IOCP / TCP)** | **Clean & fast** (`LibraryImport` / `CsWin32`, `SafeHandle` for Job/IOCP) | Same .NET interop | **Best-in-class** (`windows` crate), zero GC |
| **Iteration velocity** | **Fastest on Windows** (XAML hot reload, DataTemplates, Storyboards, `.NET 11.0.100` already installed) | Fast (AXAML), slightly more boilerplate for Win32-only hooks | Fast web UI, slower IPC plumbing between JS and Rust |
| **Cross-platform portability** | Windows-only (matches LaunchDeck's Win32 Job Object domain) | Cross-platform (unneeded for Win32 launcher) | Cross-platform |

## 4. Decision

Adopt **C# (.NET 11) + WPF** as the primary stack for LaunchDeck v2 (`src/LaunchDeck.sln`), organized into two strictly separated assemblies plus tests:

- `src/LaunchDeck.Core/` — Pure Windows task engine & system services (no UI dependency):
  - Win32 Job Objects + IOCP completion monitor (`Win32JobObject`).
  - Direct `CreateProcess` task launching (no generated `.bat` runners for terminal tasks).
  - 3-state task model: `Managed` (owned Job Object), `External` (detected outside deck), `Stopped`.
  - Dynamic Win32 TCP listener discovery (`GetExtendedTcpTable` for IPv4 + IPv6) and safe per-PID killer.
  - Streaming log capture via in-memory `LogRingBuffer` + ANSI color parser.
- `src/LaunchDeck.UI/` — Unified OOP WPF presentation layer:
  - `Theme/DesignSystem.xaml` — Central tokens (colors, corner radii `14px`/`10px`/`999px`, elevation shadows, Segoe UI + Thai font stack, button/card/badge styles).
  - `Panels/DeckPanelWindow` — Abstract OOP base window class enforcing rounded translucent chrome, smooth fade/slide transitions, unified anchor positioning, and non-clobbering `HWND_TOPMOST`.
  - `Services/FlowCoordinator` — Central state & focus coordinator managing the Floating FAB, Speed Dial rail, and active panels (`WorksDashboardPanel`, `LocalhostManagerPanel`, `AwayNotePanel`, `QuickJumpPanel`, `LogViewerPanel`).

### Key Product Decisions for v2

1. **Retire Sticky Note:** `deck/ui/stickynote.py` and `sticky_notes.json` are removed from v2 scope and omitted from the Speed Dial.
2. **Continuous Flow Navigation:** Opening Works Dashboard (or any other panel) **keeps the Speed Dial expanded** with an active indicator on the current tool; users can switch panels fluidly until explicitly toggling the FAB, pressing `Esc`, or clicking outside the entire LaunchDeck HWND group.
3. **Full Localhost Discovery:** Localhost Manager discovers **all** active listening TCP ports on the machine (IPv4 and IPv6), displays process/PID/service metadata, and supports safe 1-click termination per row.
4. **Unified Panel Feel:** Every floating panel (including Away Note prompt and overlay) inherits from `DeckPanelWindow` / `DeckOverlayWindow` and consumes `DesignSystem.xaml` so corners, spacing, typography, and motion feel identical across the entire app.

## 5. Consequences

- `.NET 11 SDK` (`11.0.100`) is already verified locally; no extra runtime installer is needed for development.
- Legacy Python files (`launchdeck_core.py`, `deck/`, `launchdeck_tray.py`, `launchdeck-helper/`) remain intact on disk during v2 development as a behavioral reference and fallback, and will be archived/removed only after v2 reaches live parity.
- All v2 work is tracked as execution-ready GitHub Issues via `node scripts/task.mjs` on branch `v2/dotnet-redesign`.
