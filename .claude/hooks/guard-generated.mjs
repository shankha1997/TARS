// PreToolUse hook (Edit|Write|MultiEdit|NotebookEdit): block direct edits to generated or secret-bearing files.
// Input: hook JSON on stdin. Exit 2 + stderr = block the tool call and tell Claude why.
import path from 'node:path';

const BLOCKED = [
  [/(^|\/)node_modules\//, 'installed dependencies', 'change package.json and run `npm install` (ask first: no new dependencies without approval)'],
  [/(^|\/)package-lock\.json$/, 'an npm lockfile', "change that folder's package.json and run `npm install` there"],
  [/^frontend\/[^/]+\/(dist|\.angular)\//, 'Angular build output / cache', 'run `npm run build` in the frontend folder'],
  [/^backend\/[^/]+\/(bin|obj)\//, '.NET build output', 'run `dotnet build` on the backend project'],
  [/^backend\/[^/]+\/keys\//, 'ASP.NET Data Protection keys (they decrypt stored reporter tokens)', 'never edit or delete them'],
  [/^backend\/[^/]+\/auth\//, 'saved Playwright sessions (they hold live cookies)', 'let the Playwright runner write them'],
  [/^backend\/[^/]+\/wwwroot\/screenshots\//, 'runtime screenshots referenced by tickets', 'leave them to the API'],
];

let raw = '';
for await (const chunk of process.stdin) raw += chunk;

let input;
try {
  input = JSON.parse(raw.replace(/^﻿/, ''));
} catch {
  process.exit(0); // never block on a payload we cannot read
}

const filePath = input?.tool_input?.file_path ?? input?.tool_input?.notebook_path;
if (!filePath) process.exit(0);

const root = process.env.CLAUDE_PROJECT_DIR || input.cwd || process.cwd();
const rel = path.relative(root, path.resolve(root, filePath)).split(path.sep).join('/');
if (rel.startsWith('..')) process.exit(0); // outside the project: not ours to police

for (const [pattern, what, instead] of BLOCKED) {
  if (pattern.test(rel)) {
    process.stderr.write(`BLOCKED: ${rel} is ${what}. Do not edit it by hand.\nInstead: ${instead}.\n`);
    process.exit(2);
  }
}
process.exit(0);
