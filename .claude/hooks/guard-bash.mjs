// PreToolUse hook (Bash|PowerShell): block dangerous shell commands before they run.
// From the course notes ("Block dangerous commands"): a hook runs every time, unlike an instruction
// the model can forget. Exit 2 + stderr = block and explain. Anything not matched runs normally.

const RULES = [
  [/\brm\s+(-[a-z]*r[a-z]*f|-[a-z]*f[a-z]*r)[a-z]*\s+(\/|~|\*|\.|[A-Za-z]:[\\/]?)(\s|$)/i, 'recursive force-delete of a root, home or whole folder'],
  [/\bRemove-Item\b[^|;]*-Recurse[^|;]*(\s|^)(['"]?[A-Za-z]:\\?['"]?|['"]?\\['"]?|~|\*)(\s|$)/i, 'recursive delete of a drive root or home'],
  [/\b(rd|rmdir)\s+\/s\b[^|;]*\s[A-Za-z]:\\?(\s|$)/i, 'deleting a drive root'],
  [/\bformat(\.com)?\s+[A-Za-z]:/i, 'formatting a drive'],
  [/\bDROP\s+(DATABASE|TABLE|SCHEMA|USER|LOGIN)\b/i, 'DROP statement (schema changes go through database/schema.sql, reviewed by a person)'],
  [/\bTRUNCATE\s+TABLE\b/i, 'TRUNCATE TABLE'],
  [/\bDELETE\s+FROM\s+(dbo\.)?\w+\s*(;|$|GO\b)/i, 'DELETE without a WHERE clause'],
  [/\bgit\s+(reset\s+--hard|clean\s+-[a-z]*f|push\s+(-f|--force)(\s|$))/i, 'destructive git command'],
  [/\bdotnet\s+user-secrets\s+(list|clear)\b/i, 'printing or wiping user secrets'],
  [/\b(type|cat|Get-Content|gc)\b[^|;]*appsettings[^|;]*\.json[^|;]*\|\s*(curl|Invoke-WebRequest|iwr|Invoke-RestMethod|irm)\b/i, 'sending config secrets over the network'],
  [/\bsqlcmd\b(?![^|;]*(?:MSSQLSERVER01|SQLEXPRESS))[^|;]*\s-S\s*["']?(localhost|\.|\(local\)|127\.0\.0\.1)["']?(\s|$)/i, 'sqlcmd against the default SQL instance (TARS only uses localhost\\SQLEXPRESS or localhost\\MSSQLSERVER01)'],
];

let raw = '';
for await (const chunk of process.stdin) raw += chunk;
let input;
try { input = JSON.parse(raw.replace(/^﻿/, '')); } catch { process.exit(0); }

const command = String(input?.tool_input?.command ?? '');
if (!command) process.exit(0);

for (const [pattern, why] of RULES) {
  if (pattern.test(command)) {
    process.stderr.write(
      `BLOCKED by .claude/hooks/guard-bash.mjs: ${why}.\n` +
      'If the user explicitly asked for this exact command, tell them it was blocked and let them run it themselves.\n',
    );
    process.exit(2);
  }
}
process.exit(0);
