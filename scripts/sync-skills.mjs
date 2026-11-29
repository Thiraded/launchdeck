#!/usr/bin/env node
// .agents/skills is the only skill source; .claude/skills is a generated copy for Claude Code.
// Usage: node scripts/sync-skills.mjs [--check]
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const source = path.join(root, ".agents", "skills");
const mirror = path.join(root, ".claude", "skills");

function files(dir, base = dir) {
    if (!fs.existsSync(dir)) return [];
    return fs.readdirSync(dir, { withFileTypes: true }).flatMap(entry => {
        const full = path.join(dir, entry.name);
        return entry.isDirectory() ? files(full, base) : [path.relative(base, full)];
    }).sort();
}

if (process.argv.includes("--check")) {
    const want = files(source);
    const have = files(mirror);
    const drift = [...new Set([...want, ...have])].filter(rel =>
        !want.includes(rel) || !have.includes(rel) ||
        !fs.readFileSync(path.join(source, rel)).equals(fs.readFileSync(path.join(mirror, rel))));
    for (const rel of drift) console.log(`drift: ${rel}`);
    console.log(drift.length ? "FAIL: run node scripts/sync-skills.mjs" : `PASS: ${want.length} skill files in sync`);
    process.exitCode = drift.length ? 1 : 0;
} else {
    fs.rmSync(mirror, { recursive: true, force: true });
    fs.cpSync(source, mirror, { recursive: true });
    console.log(`Mirrored ${fs.readdirSync(source).length} skills to .claude/skills.`);
}
