// PostToolUse hook (Edit|Write|MultiEdit): quick validation of the file that was just edited.
// Exit 2 + stderr = feed the problems back to Claude so it fixes them before moving on.
// Checks are fast (no full builds): JSON parses, Sushi design-token rules in the Angular app,
// no secrets typed into tracked files, and a syntax check for Node scripts.
import fs from 'node:fs';
import path from 'node:path';
import { spawnSync } from 'node:child_process';

let raw = '';
for await (const chunk of process.stdin) raw += chunk;
let input;
try { input = JSON.parse(raw.replace(/^﻿/, '')); } catch { process.exit(0); }

const filePath = input?.tool_input?.file_path;
if (!filePath) process.exit(0);

const root = process.env.CLAUDE_PROJECT_DIR || input.cwd || process.cwd();
const abs = path.resolve(root, filePath);
if (!fs.existsSync(abs)) process.exit(0);
const rel = path.relative(root, abs).split(path.sep).join('/');
if (rel.startsWith('..') || /(^|\/)node_modules\//.test(rel)) process.exit(0);

const ext = path.extname(abs).toLowerCase();
const text = fs.readFileSync(abs, 'utf8');
const lines = text.split(/\r?\n/);
const problems = [];

// 1. JSON must parse (appsettings.json allows comments, so skip files that clearly use them).
if (ext === '.json' && !/^\s*\/\//m.test(text)) {
  try { JSON.parse(text.replace(/^﻿/, '')); } catch (e) { problems.push(`Invalid JSON: ${e.message}`); }
}

// 2. Sushi design system (CLAUDE.md rule, .claude/rules/03-frontend-style.md):
//    Angular components use semantic tokens from src/styles.scss, never raw colours or the Inter font.
if (/^frontend\/[^/]+\/src\/app\/.+\.(ts|html|scss|css)$/.test(rel)) {
  const HEX = /(?<![&\w-])#(?:[0-9a-fA-F]{8}|[0-9a-fA-F]{6}|[0-9a-fA-F]{3})\b/;
  const RGB = /\brgba?\(\s*\d/;
  const INTER = /['"]Inter['"]|font-family:\s*Inter\b/;
  const allow = /theme-color|token-ok/; // ThemeService meta colour, or an explicit "token-ok" comment
  lines.forEach((line, i) => {
    if (allow.test(line)) return;
    if (HEX.test(line)) problems.push(`Line ${i + 1}: raw hex colour. Use a token from src/styles.scss (var(--accent), var(--ink-2), ...).`);
    if (RGB.test(line)) problems.push(`Line ${i + 1}: raw rgb()/rgba() colour. Add or reuse a token in src/styles.scss.`);
    if (INTER.test(line)) problems.push(`Line ${i + 1}: Inter is not TARS's font. Use var(--font) (DM Sans) or var(--mono).`);
  });
}

// 3. Secrets must not be typed into tracked files (rule 02-guardrails). appsettings.json is the user's
//    local config and is checked separately by a person; everything else must stay clean.
if (!/appsettings(\.[\w-]+)?\.json$/.test(rel) && !/\.claude\/hooks\//.test(rel)) {
  const SECRET = [
    [/AIza[0-9A-Za-z_-]{30,}/, 'a Google/Gemini API key'],
    [/\b[a-z]{4} [a-z]{4} [a-z]{4} [a-z]{4}\b(?=.*(password|app.?pass))/i, 'a Gmail app password'],
    [/-----BEGIN (RSA |EC )?PRIVATE KEY-----/, 'a private key'],
    [/\beyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\b/, 'a JWT'],
  ];
  lines.forEach((line, i) => {
    for (const [re, what] of SECRET) if (re.test(line)) problems.push(`Line ${i + 1}: looks like ${what}. Keep secrets in user-secrets or environment variables, never in files.`);
  });
}

// 4. Node scripts (hooks, MCP server): syntax check only.
if (['.js', '.mjs', '.cjs'].includes(ext) && !/^frontend\//.test(rel)) {
  const r = spawnSync(process.execPath, ['--check', abs], { encoding: 'utf8', timeout: 15000 });
  if (r.status !== null && r.status !== 0) problems.push(`Syntax error:\n${`${r.stderr || r.stdout}`.trim().split(/\r?\n/).slice(0, 8).join('\n')}`);
}

if (problems.length) {
  process.stderr.write(`VALIDATION FAILED for ${rel}:\n- ${problems.slice(0, 20).join('\n- ')}\nFix these before continuing.\n`);
  process.exit(2);
}
process.exit(0);
