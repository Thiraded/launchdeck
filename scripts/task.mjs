#!/usr/bin/env node
// GitHub Issues backend for the task workflow.
// Needs `gh` logged in with repo scope; runs against the repo of the current directory.
//
// Mapping: issue number -> id `<n>-<SYSTEM>` | label status:* -> status | closed -> DONE,
// closed as "not planned" -> ARCHIVED | label route:FAST|MID|FULL | label sys:<SYSTEM> |
// `task-meta` block in the body -> series, owner, route, files_areas | comments -> evidence.
import fs from "node:fs";
import path from "node:path";
import { spawnSync } from "node:child_process";

const ROOT = process.cwd();
const STATUS_LABEL = {
    READY: "status:ready",
    "IN PROGRESS": "status:in-progress",
    BLOCKED: "status:blocked",
    VALIDATION: "status:validation",
    REVIEW: "status:review",
    INTEGRATION: "status:integration",
};
const LABEL_STATUS = Object.fromEntries(Object.entries(STATUS_LABEL).map(([s, l]) => [l, s]));
const ROUTES = new Set(["FAST", "MID", "FULL"]);
const ACTIVE = new Set(["IN PROGRESS", "VALIDATION", "REVIEW", "INTEGRATION"]);
const PLACEHOLDER_PATH = "exact/path/to/change";
const DEFAULT_SERIES = "main";
const DEFAULT_BYTES = 12000;
const REQUIRED_HANDOFF_SECTIONS = [
    "Context & Problem",
    "Scope & Boundaries",
    "Implementation Plan & Decisions",
    "Pitfalls & Re-plan Triggers",
    "Acceptance Criteria",
    "Verification Plan",
];

function missingHandoffSections(body) {
    const src = body || "";
    return REQUIRED_HANDOFF_SECTIONS.filter((h) => {
        const re = new RegExp(`^##\\s*${h.replace(/[.*+?^${}()|[\\]\\\\]/g, "\\\\$&")}\\s*$`, "im");
        return !re.test(src);
    });
}
// TASK_GH_JS lets tests run a fake gh (a node script) instead of the real CLI.
const GH = process.env.TASK_GH_JS ? [process.execPath, process.env.TASK_GH_JS] : ["gh"];

function gh(args, { input, allowFail = false } = {}) {
    const r = spawnSync(GH[0], [...GH.slice(1), ...args], { encoding: "utf8", input, cwd: ROOT, maxBuffer: 64 * 1024 * 1024 });
    if (r.error) throw new Error(`cannot run gh: ${r.error.message}`);
    if (r.status !== 0 && !allowFail) throw new Error(`gh ${args.slice(0, 2).join(" ")} failed: ${(r.stderr || r.stdout).trim()}`);
    return r.stdout;
}

const FIELDS = "number,title,state,stateReason,labels,body,url";

function parseMeta(body) {
    const m = /```task-meta\r?\n([\s\S]*?)```/.exec(body || "");
    const meta = { series: DEFAULT_SERIES, owner: "unassigned", route: "", created: "", files: [] };
    if (!m) return { ...meta, has: false };
    let inFiles = false;
    for (const line of m[1].split(/\r?\n/)) {
        const f = /^\s+-\s+(.+)$/.exec(line);
        if (inFiles && f) { meta.files.push(f[1].trim()); continue; }
        const kv = /^([\w-]+):\s*(.*)$/.exec(line);
        if (!kv) continue;
        inFiles = kv[1] === "files_areas";
        if (kv[1] === "series") meta.series = kv[2].trim();
        if (kv[1] === "owner") meta.owner = kv[2].trim() || "unassigned";
        if (kv[1] === "route") meta.route = kv[2].trim();
        if (kv[1] === "created") meta.created = kv[2].trim();
    }
    return { ...meta, has: true };
}

function metaBlock({ series, owner, route, created, files }) {
    const lines = [`series: ${series}`, `owner: ${owner}`, `route: ${route}`];
    if (created) lines.push(`created: ${created}`);
    lines.push("files_areas:", ...files.map((f) => `    - ${f}`));
    return `\`\`\`task-meta\n${lines.join("\n")}\n\`\`\``;
}

function withMeta(body, meta) {
    const block = metaBlock(meta);
    return /```task-meta\r?\n[\s\S]*?```/.test(body) ? body.replace(/```task-meta\r?\n[\s\S]*?```/, block) : `${block}\n\n${body}`;
}

function toTask(i) {
    const labels = (i.labels || []).map((l) => l.name);
    const meta = parseMeta(i.body);
    const statusLabel = labels.find((l) => LABEL_STATUS[l]);
    const closed = String(i.state).toUpperCase() === "CLOSED";
    const status = closed
        ? (/NOT/i.test(String(i.stateReason || "")) ? "ARCHIVED" : "DONE")
        : statusLabel ? LABEL_STATUS[statusLabel] : "UNKNOWN";
    const system = (labels.find((l) => l.startsWith("sys:")) || "sys:TASK").slice(4);
    const route = (labels.find((l) => l.startsWith("route:")) || "").slice(6) || meta.route;
    return { number: i.number, id: `${i.number}-${system}`, system, title: i.title, status, owner: meta.owner, route, series: meta.series, files: meta.files, hasMeta: meta.has, labels, body: i.body || "", url: i.url, closed };
}

function listIssues(state = "open") {
    return JSON.parse(gh(["issue", "list", "--state", state, "--limit", "500", "--json", FIELDS])).map(toTask);
}

function getIssue(query) {
    const q = String(query ?? "").trim();
    const n = /^#?(\d+)(?:-[\w-]*)?$/.exec(q);
    if (n) return toTask(JSON.parse(gh(["issue", "view", n[1], "--json", FIELDS])));
    const found = listIssues("open").filter((t) => t.title.toLowerCase().includes(q.toLowerCase()) || t.id.toLowerCase() === q.toLowerCase());
    if (!found.length) throw new Error(`task not found: ${query}`);
    if (found.length > 1) throw new Error(`ambiguous task: ${found.map((t) => t.id).join(", ")}`);
    return found[0];
}

const print = (t, json = false) => {
    if (json) return console.log(JSON.stringify({ ...t, body: undefined }, null, 2));
    console.log(`${t.id} ${t.status} ${t.title} | owner: ${t.owner}\nissue: ${t.url}`);
};

// Labels are created on first use; a missing label makes gh refuse, so create them and retry once.
const LABEL_COLORS = { status: "1d76db", route: "fbca04", sys: "5319e7" };
function initLabels(quiet = false) {
    const all = [...Object.values(STATUS_LABEL), ...[...ROUTES].map((r) => `route:${r}`)];
    for (const l of all) gh(["label", "create", l, "--color", LABEL_COLORS[l.split(":")[0]], "--force"]);
    if (!quiet) console.log(`labels ready: ${all.length}`);
}
function withLabels(fn) {
    try { return fn(); } catch (e) {
        if (!/label/i.test(String(e.message)) || !/not found|could not|does not exist/i.test(String(e.message))) throw e;
        initLabels(true);
        return fn();
    }
}
function ensureSystemLabel(system) {
    gh(["label", "create", `sys:${system}`, "--color", LABEL_COLORS.sys, "--force"]);
}

const overlaps = (a, b) => a !== PLACEHOLDER_PATH && b !== PLACEHOLDER_PATH && (a === b || a.startsWith(`${b}/`) || b.startsWith(`${a}/`));

function conflictsFor(task) {
    return listIssues("open")
        .filter((o) => o.number !== task.number && ACTIVE.has(o.status))
        .map((o) => ({ o, paths: o.files.filter((f) => task.files.some((g) => overlaps(f, g))) }))
        .filter((c) => c.paths.length);
}

function setStatus(query, status, { expect = null, force = false, owner = null } = {}) {
    const t = getIssue(query);
    if (expect && !expect.includes(t.status)) throw new Error(`${t.id} must be ${expect.join(" or ")} before this transition (is ${t.status})`);
    if (status === "IN PROGRESS" && !force) {
        if (t.status === "IN PROGRESS" && owner && owner !== t.owner) throw new Error(`${t.id} is already in progress (owner: ${t.owner}); use --force to take over`);
        const clash = conflictsFor(t);
        if (clash.length) throw new Error(`files_areas overlap with open work: ${clash.map((c) => `${c.o.id} (${c.o.owner}): ${c.paths.join(", ")}`).join("; ")}; use --force to override`);
    }
    const closing = status === "DONE" || status === "ARCHIVED";
    const drop = t.labels.filter((l) => LABEL_STATUS[l] && (closing || STATUS_LABEL[status] !== l));
    const add = closing || t.labels.includes(STATUS_LABEL[status]) ? [] : [STATUS_LABEL[status]];
    if (add.length || drop.length) {
        const args = ["issue", "edit", String(t.number)];
        for (const l of add) args.push("--add-label", l);
        for (const l of drop) args.push("--remove-label", l);
        withLabels(() => gh(args));
    }
    if (owner && owner !== t.owner) {
        const currentMeta = parseMeta(t.body);
        gh(["issue", "edit", String(t.number), "--body-file", "-"], { input: withMeta(t.body, { series: t.series, owner, route: t.route, created: currentMeta.created, files: t.files }) });
    }
    if (closing && !t.closed) gh(["issue", "close", String(t.number), "--reason", status === "DONE" ? "completed" : "not planned"]);
    if (!closing && t.closed) gh(["issue", "reopen", String(t.number)]);
    console.log(`updated ${t.id}: status set to ${status}`);
}

function createTask(args) {
    const val = (flag, fallback) => (args.includes(flag) ? args[args.indexOf(flag) + 1] : fallback);
    const has = (flag) => args.includes(flag);
    const system = String(val("--system", "FEATURE")).toUpperCase();
    const title = val("--title", "New Task");
    const route = String(val("--route", "MID")).toUpperCase();
    const owner = val("--owner", "unassigned");
    const files = (val("--files", "") || "").split(",").map((s) => s.trim()).filter(Boolean);
    if (!ROUTES.has(route)) throw new Error("route must be FAST, MID, or FULL");
    const bodyFile = val("--body-file", "");
    const allowIncomplete = has("--allow-incomplete");
    const created = new Date().toISOString().slice(0, 10);
    const decisionNote = route === "FULL"
        ? "1. Authority, contract, persistence, and affected-consumer decisions (name exact files & symbols before coding)."
        : "1. Ordered implementation steps naming exact files, functions/symbols, and key design trade-offs.";
    const text = bodyFile
        ? fs.readFileSync(bodyFile, "utf8")
        : `## Context & Problem
${title}

- **Current behavior:** Describe what happens today with exact \`file:line\` references.
- **Desired behavior:** Describe what should happen after this task.
- **References:** Link related issues, docs, or specs.

## Scope & Boundaries
### In Scope
- Targeted changes within \`files_areas\`.

### Out of Scope
- Unrelated refactors and other owners' files.

## Implementation Plan & Decisions
${decisionNote}

## Pitfalls & Re-plan Triggers
- Known gotchas, invariants, or edge cases to preserve.
- **Re-plan / Escalate if:** State explicit conditions where the executor should stop and escalate rather than improvise.

## Acceptance Criteria
- [ ] Requested behavior implemented and verified.
- [ ] Affected \`docs/\` updated with current \`Last Updated\` date (if behavior/contracts changed).

## Verification Plan
- Exact commands and expected pass outputs per \`docs/VERIFICATION.md\` (e.g. \`dotnet test\`).
- Live runtime / visual checks (if visible UI changed).

## Handoff & Evidence
- Record dated check outputs and visual proof via \`node scripts/task.mjs note ID --text "..."\` following Section 4 of \`docs/VERIFICATION.md\`.
- Include: Audit Trail, Evidence & Visual Proof, Independent Verification Steps, Honest Caveats, and Next Action.`;
    const parsedMeta = parseMeta(text);
    const resolvedFiles = files.length ? files : parsedMeta.files;
    if (bodyFile && !allowIncomplete) {
        const missing = missingHandoffSections(text);
        if (missing.length) {
            throw new Error(`handoff spec missing required sections: ${missing.map((h) => `## ${h}`).join(", ")} (or pass --allow-incomplete)`);
        }
        if (!resolvedFiles.length || resolvedFiles.every((f) => f === PLACEHOLDER_PATH)) {
            throw new Error("handoff ticket requires concrete --files a,b (or non-placeholder files_areas in task-meta)");
        }
    }
    const body = withMeta(text, {
        series: val("--series", DEFAULT_SERIES),
        owner,
        route,
        created,
        files: resolvedFiles.length ? resolvedFiles : [PLACEHOLDER_PATH],
    });
    ensureSystemLabel(system);
    const out = withLabels(() => gh(["issue", "create", "--title", title, "--body-file", "-", "--label", STATUS_LABEL.READY, "--label", `route:${route}`, "--label", `sys:${system}`], { input: body }));
    console.log(`created ${out.trim().split(/\r?\n/).pop()}`);
}

function editTask(args) {
    const t = getIssue(args[0]);
    const rest = args.slice(1);
    const val = (flag, fallback) => (rest.includes(flag) ? rest[rest.indexOf(flag) + 1] : fallback);
    const bodyFile = val("--body-file", "");
    if (!bodyFile) throw new Error("edit needs --body-file PATH");
    const allowIncomplete = rest.includes("--allow-incomplete");
    const title = val("--title", "");
    const filesArg = val("--files", "");
    const files = filesArg ? filesArg.split(",").map((s) => s.trim()).filter(Boolean) : [];
    const text = fs.readFileSync(bodyFile, "utf8");
    if (!allowIncomplete) {
        const missing = missingHandoffSections(text);
        if (missing.length) {
            throw new Error(`handoff spec missing required sections: ${missing.map((h) => `## ${h}`).join(", ")} (or pass --allow-incomplete)`);
        }
    }
    const existingMeta = parseMeta(t.body);
    const inputMeta = parseMeta(text);
    const resolvedFiles = files.length ? files : inputMeta.files.length ? inputMeta.files : t.files;
    if (!allowIncomplete && (!resolvedFiles.length || resolvedFiles.every((f) => f === PLACEHOLDER_PATH))) {
        throw new Error("handoff ticket requires concrete --files a,b (or non-placeholder files_areas)");
    }
    const body = withMeta(text, {
        series: existingMeta.series || t.series || DEFAULT_SERIES,
        owner: existingMeta.owner || t.owner || "unassigned",
        route: existingMeta.route || t.route || "MID",
        created: existingMeta.created || new Date().toISOString().slice(0, 10),
        files: resolvedFiles.length ? resolvedFiles : [PLACEHOLDER_PATH],
    });
    const ghArgs = ["issue", "edit", String(t.number), "--body-file", "-"];
    if (title) ghArgs.push("--title", title);
    gh(ghArgs, { input: body });
    console.log(`updated ${t.id}: body updated`);
}

function note(args) {
    const t = getIssue(args[0]);
    const i = args.indexOf("--text");
    const f = args.indexOf("--file");
    const text = i >= 0 ? args[i + 1] : f >= 0 ? fs.readFileSync(args[f + 1], "utf8") : "";
    if (!text.trim()) throw new Error('note needs --text "..." or --file PATH');
    gh(["issue", "comment", String(t.number), "--body-file", "-"], { input: `${new Date().toISOString().slice(0, 10)}: ${text.trim()}` });
    console.log(`noted ${t.id}`);
}

function clip(text, limit) {
    const bytes = Buffer.from(text);
    if (bytes.length <= limit) return text;
    const marker = "\n[truncated; run `task.mjs show ID` or open the issue for the rest]\n";
    let end = limit - Buffer.byteLength(marker);
    const decoder = new TextDecoder("utf-8", { fatal: true });
    while (end > 0) { try { return decoder.decode(bytes.subarray(0, end)) + marker; } catch { end--; } }
    return marker;
}

function context(query, args) {
    let maxBytes = DEFAULT_BYTES;
    const files = [];
    for (let i = 0; i < args.length; i++) {
        if (args[i] === "--max-bytes") {
            maxBytes = Number(args[++i]);
            if (!Number.isSafeInteger(maxBytes) || maxBytes < 256) throw new Error("--max-bytes must be an integer >= 256");
        } else if (args[i] === "--file") files.push(args[++i]);
        else throw new Error(`unsupported context option: ${args[i]}; use --file PATH for an explicit file`);
    }
    const t = getIssue(query);
    const sections = t.body.split(/(?=^## )/m);
    const priority = /^## (?:Context & Problem|Goal|Scope & Boundaries|Scope|Out of Scope|Implementation Plan & Decisions|Decisions & Consumers|Pitfalls & Re-plan Triggers|Acceptance Criteria|Verification Plan|Handoff & Evidence|Next action|Result)\s*$/im;
    const body = [sections[0], ...sections.slice(1).filter((s) => priority.test(s)), ...sections.slice(1).filter((s) => !priority.test(s))].join("");
    const comments = (JSON.parse(gh(["issue", "view", String(t.number), "--json", "comments"])).comments || []).slice(-5)
        .map((c) => `- ${String(c.body).trim().slice(0, 1500)}`).join("\n");
    let result = `# Task ${t.id} [${t.status}] ${t.title}\nIssue: ${t.url}\nBudget: ${maxBytes} UTF-8 bytes; issue only by default.\nRead AGENTS.md once; select topic docs only as needed.\n\n${body}${comments ? `\n## Latest evidence comments\n${comments}\n` : ""}`;
    const realRoot = fs.realpathSync(ROOT);
    for (const name of files) {
        const file = fs.realpathSync(path.resolve(ROOT, name));
        const rel = path.relative(realRoot, file);
        if (rel === ".." || rel.startsWith(`..${path.sep}`) || path.isAbsolute(rel)) throw new Error("context file escapes repository");
        if (!fs.statSync(file).isFile()) throw new Error("--file requires a file, not a directory");
        const bytes = fs.readFileSync(file);
        if (bytes.includes(0)) throw new Error("context files must be UTF-8 text");
        result += `\n## Explicit file: ${name}\n\n${new TextDecoder("utf-8", { fatal: true }).decode(bytes)}`;
    }
    process.stdout.write(clip(result, maxBytes));
}

function board() {
    const open = listIssues("open");
    const rows = open.map((t) => `| \`${t.id}\` | ${t.status} | ${t.owner.replace(/\|/g, " / ")} | [${t.title}](${t.url}) |`);
    console.log(`# Tasks\n\n## Open tasks\n\n| Task | Status | Owner | Issue |\n| --- | --- | --- | --- |\n${rows.join("\n")}`);
}

function check(args = []) {
    const strict = args.includes("--strict");
    const errors = [];
    const warnings = [];
    const open = listIssues("open");
    for (const t of open) {
        const statuses = t.labels.filter((l) => LABEL_STATUS[l]);
        const routes = t.labels.filter((l) => l.startsWith("route:"));
        if (statuses.length !== 1) errors.push(`#${t.number}: needs exactly one status:* label (has ${statuses.length})`);
        if (routes.length !== 1 || !ROUTES.has(routes[0].slice(6))) errors.push(`#${t.number}: needs one route:FAST|MID|FULL label`);
        if (!t.hasMeta) errors.push(`#${t.number}: missing task-meta block`);
        else if (!t.files.length) errors.push(`#${t.number}: files_areas is empty`);
        if (t.files.includes(PLACEHOLDER_PATH)) {
            const msg = `#${t.number}: placeholder files_areas (${PLACEHOLDER_PATH})`;
            if (strict) errors.push(msg);
            else warnings.push(msg);
        }
        const missing = missingHandoffSections(t.body);
        if (missing.length) {
            const msg = `#${t.number}: missing handoff sections (${missing.join(", ")})`;
            if (strict) errors.push(msg);
            else warnings.push(msg);
        }
    }
    for (const w of warnings) console.log(`warn: ${w}`);
    if (errors.length) throw new Error(errors.join("\n"));
    console.log(`ok: ${open.length} open issues checked`);
}

function usage() {
    console.log("Usage: node scripts/task.mjs init | list [--all] | board | show ID [--json] | check [--strict] | context ID [--file PATH] [--max-bytes N] | note ID --text TEXT | start ID [--owner NAME] [--force] | validate ID | review ID | done ID | archive ID | restore ID | create --system SYSTEM --title TITLE [--route FAST|MID|FULL] [--owner NAME] [--files a,b] [--body-file PATH] [--allow-incomplete] | edit ID --body-file PATH [--files a,b] [--title TITLE] [--allow-incomplete] | next-id | lock-status   (backend: GitHub issues)");
}

const args = process.argv.slice(2);
const command = args.shift() || "help";
const flag = (f) => args.includes(f);
const flagVal = (f) => (args.includes(f) ? args[args.indexOf(f) + 1] : null);

try {
    if (["help", "--help", "-h"].includes(command)) usage();
    else if (command === "init") initLabels();
    else if (command === "next-id") console.log("(assigned by GitHub on create)");
    else if (command === "lock-status") console.log("lock: n/a (GitHub issues; start checks status and files_areas overlap instead)");
    else if (command === "list") (flag("--all") ? listIssues("all") : listIssues("open")).forEach((t) => print(t));
    else if (command === "show") print(getIssue(args[0]), flag("--json"));
    else if (command === "board") board();
    else if (command === "check") check(args);
    else if (command === "context") context(args[0], args.slice(1));
    else if (command === "note") note(args);
    else if (command === "create") createTask(args);
    else if (command === "edit") editTask(args);
    else if (command === "start") setStatus(args[0], "IN PROGRESS", { force: flag("--force"), owner: flagVal("--owner") });
    else if (command === "validate") setStatus(args[0], "VALIDATION");
    else if (command === "review") setStatus(args[0], "REVIEW");
    else if (command === "done") setStatus(args[0], "DONE");
    else if (command === "archive") setStatus(args[0], "ARCHIVED");
    else if (command === "restore") setStatus(args[0], "READY", { expect: ["ARCHIVED", "DONE"] });
    else { console.error(`task: unknown command: ${command}`); process.exitCode = 1; }
} catch (error) {
    console.error(`task: ${error instanceof Error ? error.message : String(error)}`);
    process.exitCode = 1;
}
