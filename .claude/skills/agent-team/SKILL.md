---
disable-model-invocation: true
name: agent-team
description: Choose and coordinate multi-agent teams for tasks. Defines role specialization, capability tiers, zero-conflict handoffs, and verification workflows.
---

# Multi-Agent Team

Use this skill when coordinating multiple agents to solve complex, multi-faceted, or reference-driven tasks in this project. It provides a structured, role-based workflow that separates planning, research, core execution, fast utility work, visual inspection, and verification without file conflicts or scope creep.

---

## 1. Role Specialization & Responsibilities

The team is structured into 6 distinct roles. Each role has clear boundaries, tool privileges, and recommended reasoning capabilities:

### 1. Manager (Lead Planner & Scope Gatekeeper)
- **Primary Responsibility:** Owns the task lifecycle, overall scope, requirement breakdown, and final acceptance. Authors execution-ready English handoff tickets (`node scripts/task.mjs create --body-file ...` with exact files/symbols, pitfalls & re-plan triggers, and verification plan) and compares deliverables against reference specifications or design inputs.
- **Boundaries:** Does **not** write production code directly. Protects architectural integrity and prevents feature creep.
- **Tool Access:** Task board CLI (`node scripts/task.mjs`), read tools, subagent dispatch/messaging.
- **Recommended Capability:** **High Reasoning Tier** (deep contextual comprehension, trade-off evaluation, and strategic planning).

### 2. Researcher (Tech & Solution Scout)
- **Primary Responsibility:** Investigates technical viability, external libraries, project skills/MCP tools, data contracts, and implementation patterns before coding begins.
- **Boundaries:** Produces actionable solution briefs and summaries; does not modify project code.
- **Tool Access:** Read tools, documentation navigation.
- **Recommended Capability:** **Balanced / Standard Reasoning Tier** (efficient technical synthesis, focused problem-solving).

### 3. Coder (Core Executor)
- **Primary Responsibility:** Implements core application logic, architectural seams, UI components, and integrations strictly within the assigned `files_areas`.
- **Boundaries:** Stays within the files and requirements assigned by the Manager. Escalates out-of-scope decisions instead of guessing.
- **Tool Access:** File reading, targeted file writing/patching, build/dev check commands.
- **Recommended Capability:** **High to Balanced Reasoning Tier** (precise code generation, spatial/data logic, strict type adherence).

### 4. Helper (Fast Sub-Worker)
- **Primary Responsibility:** Handles high-volume, repetitive, or mechanical tasks delegated by the Coder (e.g., boilerplates, catalog additions, schema formatting, class mapping, batch regex replaces).
- **Boundaries:** Limited to explicit, narrow file paths with established templates.
- **Tool Access:** Targeted file modification on assigned files only.
- **Recommended Capability:** **Lightweight / Fast Utility Tier** (optimized for low latency, high throughput, and token efficiency).

### 5. Visual Critic (Reference & UX Inspector)
- **Primary Responsibility:** Compares actual web UI, rendering, camera framing, layout, colors, and motion against provided reference videos, mockups, or screenshots. Provides concrete delta feedback to the Coder.
- **Boundaries:** Reports observational discrepancies; does not edit code directly.
- **Tool Access:** Image viewing, browser page inspection, screenshot tools.
- **Recommended Capability:** **Multimodal / Vision-Enabled Tier** (high-fidelity visual comparison, spatial alignment discernment).

### 6. Auditor / QA (Verification Gatekeeper)
- **Primary Responsibility:** Independently validates the solution before handback. Runs type checks, automated tests, link checkers, `git-impact`, and scope validation.
- **Boundaries:** Strictly read-only and verification. Reports pass/fail evidence without editing implementation files.
- **Tool Access:** Read tools, test runners, git status/diff inspection.
- **Recommended Capability:** **Deterministic / Standard Verification Tier** (rigorous adherence to acceptance criteria and zero-tolerance for regressions).

---

## 2. Multi-Agent Collaboration Workflow (Pipeline)

To prevent file collision and chaotic edits, agents operate in an ordered pipeline:

```text
[Reference / User Request]
            ↓
       1. Manager ── (Defines Scope, creates execution-ready handoff GitHub Issue via scripts/task.mjs create --body-file)
            ↓
       2. Researcher ── (Explores tech stack, MCP tools, contracts; delivers Solution Brief)
            ↓
       3. Coder ── (Moves task to IN PROGRESS; implements core logic)
            ├─→ Delegates repetitive sub-tasks to Helper (e.g. data catalogs, boilerplate)
            ↓
       4. Visual Critic ── (Inspects UI/rendering vs reference; feeds visual deltas back to Coder)
            ↓
       5. Auditor / QA ── (Runs validation, scope-check, typechecks; records dated evidence)
            ↓
       6. Manager ── (Reviews acceptance criteria & visual match; closes issue as DONE after user acceptance)
```

---

## 3. Concurrency & Collision Prevention Rules

1. **Strict File Ownership (`files_areas`):**
   - No two agents may have write access to the same file concurrently.
   - If a Coder spawns a Helper, the Helper's writable paths must be mutually exclusive from what the Coder is actively editing.

2. **Single Work Register (`scripts/task.mjs`):**
   - All state transitions and task modifications go through `node scripts/task.mjs`.
   - `start ID` refuses overlapping `files_areas` across active GitHub Issues unless `--force` is explicitly passed.

3. **Single Decision Maker:**
   - The Manager remains the sole authority for scope changes and task closure. Subagents report facts, evidence, and completed work, but do not mark tasks `DONE`.
