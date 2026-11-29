---
name: verify-before-done
description: Enforce deterministic automated checks and collect verifiable runtime evidence before reporting any task complete (adapted from docs/VERIFICATION.md).
---

# Verify Before Done

Follow the **Upside-Down Pyramid of Verification** in [docs/VERIFICATION.md](../../../docs/VERIFICATION.md): automated checks first, concrete evidence second, no unverified verbal claims.

## Steps

1. **Identify Affected Surfaces:** Determine which surfaces changed (Core/Domain, Backend/API, Frontend/UI, Persistence/Contracts, or CI/Release).
2. **Check Compatibility & Guardrails:** Verify shared schemas/contracts, auth/security invariants, and project guardrails defined in `AGENTS.md`.
3. **Run Deterministic Checks & Capture Visual Proof:**
   - Run the project verification suite: `dotnet test` (plus any surface-specific typecheck, lint, or test commands).
   - For visible UI/theme changes: capture fresh **screenshots** after the final edit (saved under `docs/evidence/` when part of a task), covering applicable visual modes (e.g., Light and Dark).
   - For GitHub Releases / CI: verify `gh run list` / `gh run view <id>` and `gh release view <tag> --json url,assets`.
   - If a bug keeps recurring, add a deterministic automated check in `scripts/` before wrapping up.
4. **Clean Up Sandbox / Temp Data:** Ensure temporary servers stop cleanly and no stray build/test artifacts remain.
5. **Report With Audit Trail, Visual Proof, User Verification Steps & Caveats:**
   - **Audit Trail:** List every edited/created file + symbol name + rationale and exact `git diff` command.
   - **Verified Evidence & Screenshots:** Paste fresh post-edit pass/fail counts and explain what each screenshot/log proves.
   - **How the User Can Verify Independently:** Provide copyable re-run commands and a short 1–3 step click/endpoint spot-check guide.
   - **Honest Caveats:** Explicitly note any untested OS, live server, or DB environment.
