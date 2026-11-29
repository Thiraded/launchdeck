---
name: daily-report
description: Summarize recent commits from 21:00 yesterday to now as a short, plain-language Thai progress report with commit evidence. Use for daily reports, progress updates, "รายงานความคืบหน้า", or "สรุปงาน".
---

# Daily Progress Report

Collect all commits between **21:00 yesterday (local time)** and **now**, then present a short, human-friendly Thai progress update with commit hashes as evidence.

## Steps

1. **Fetch commits** in a single shell command:
   ```powershell
   git log --since="yesterday 21:00" --format="%h %ai %s"
   ```
   - Inspect `git show --stat <hash>` only if a commit subject is too vague to understand the user-facing outcome.

2. **Synthesize into plain human language (Thai)**:
   - Write the entire report in **Thai**, using plain, outcome-focused language for progress reporting.
   - Group related commits into 2–6 concise bullet points describing **what improved or was accomplished** from a user/stakeholder perspective (e.g., stability, usability, reliability, documentation).
   - Describe the benefit ("ระบบเสถียรขึ้น", "ใช้งานสะดวกขึ้น", "จัดระเบียบเอกสาร") rather than code diffs, file paths, function names, or internal architecture.
   - Attach the exact short commit hash(es) at the end of each bullet as evidence, e.g. `(`\`5c3f9dd\``, `\`a6b96e1\``)`.
   - If no commits exist in the time window, state that plainly in Thai; report only observed entries.

## Output Format

Wrap the entire report in a single fenced code block (` ``` `) so the user can copy it in one click. Inside the block, use clean plain-text/Markdown structure (`#` headers, `>` time range in `HH:MM DD/MM/YYYY – HH:MM DD/MM/YYYY` format, and `-` bullets) for scannability, with no Issues section:

````markdown
```
# สรุปความคืบหน้าประจำวัน
> 21:00 26/11/2026 – 19:28 27/11/2026

## ความคืบหน้า
- <สรุปผลลัพธ์> (`<hash>`, `<hash>`)
- <สรุปผลลัพธ์> (`<hash>`)
```
````
