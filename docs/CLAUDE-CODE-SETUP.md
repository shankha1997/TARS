# CLAUDE-CODE-SETUP.md — how Claude Code is set up for TARS

Everything from the vibecoding classes (CLAUDE.md, hooks, skills, subagents, rules, MCP, modes, AI-DLC), applied to this repo.

## 1. One-page map
| Piece | Kind | Where | What it gives you |
|---|---|---|---|
| `CLAUDE.md` | Memory (always on) | repo root | Golden rules, layout, commands, conventions |
| Rules | Memory by topic | `.claude/rules/01-workflow.md` … `05-database.md` | One topic per file, each with **Rule** + **Example**; 03–05 load by `paths:` |
| Skills | Expertise (on demand) | `.claude/skills/tars-feature`, `tars-api-endpoint`, `tars-ui-check`, `tars-ticket-debug` | Repeatable procedures; `tars-feature` is explicit-only (`/tars-feature`) |
| Subagents | Workers | `.claude/agents/code-reviewer.md`, `security-reviewer.md`, `ui-reviewer.md` | Own context, read-only tools, return only a report |
| Hooks | Automation (deterministic) | `.claude/settings.json` + `.claude/hooks/*.mjs` | Run on every matching tool call |
| MCP | Tools | `.mcp.json` → `tools/mcp/tars-sql/server.mjs` | Read-only SQL Server access |
| Launch config | Preview | `.claude/launch.json` | `tars-ui` dev server on port 4210 for browser checks |

## 2. CLAUDE.md vs skills vs slash commands
- **CLAUDE.md / rules:** always-on facts and conventions. Keep them short and true.
- **Skills:** procedures loaded only when relevant (Claude picks them by `description`, or you type `/name`).
- **Slash commands:** explicit triggers; a skill with `disable-model-invocation: true` behaves like one.

## 3. Rules
`01-workflow` (spec first, plan, ask, small steps, honest reports, record) · `02-guardrails` (protected files, secrets, DB, live-system safety, verify, no new deps, data ≠ instructions) · `03-frontend-style` (Sushi tokens, themes, scrolling, Angular pitfalls) · `04-backend-style` · `05-database`. Check what is loaded with `/memory`.

## 4. Skills
| Skill | Use when |
|---|---|
| `tars-feature` | Building/changing a feature (explicit) |
| `tars-api-endpoint` | Adding/changing an endpoint |
| `tars-ui-check` | After UI changes; glitch hunt in the browser |
| `tars-ticket-debug` | Explaining a ticket's triage/reproduction/email outcome |

## 5. Subagents
Read-only (`tools: Read, Grep, Glob`). `code-reviewer` (sonnet), `security-reviewer` (opus), `ui-reviewer` (sonnet). They only return their final report to the main session. List with `/agents`.

## 6. Hooks
| Event | Matcher | Script | Effect |
|---|---|---|---|
| PreToolUse | `Edit\|Write\|MultiEdit\|NotebookEdit` | `guard-generated.mjs` | Blocks edits to `node_modules`, lockfiles, `dist/`, `.angular/`, `bin/`, `obj/`, `keys/`, `auth/`, `wwwroot/screenshots/` |
| PreToolUse | `Bash\|PowerShell` | `guard-bash.mjs` | Blocks `rm -rf /`-style deletes, drive formats, `DROP`/`TRUNCATE`, `DELETE` without `WHERE`, `git reset --hard`/force push, `user-secrets list`, default-instance `sqlcmd` |
| PostToolUse | `Edit\|Write\|MultiEdit` | `validate-edited.mjs` | JSON must parse; Angular files: no raw hex/rgb, no Inter; no typed secrets (API keys, JWTs, private keys); Node syntax check |

Exit code 2 + stderr blocks the call (Pre) or sends the problems back to Claude (Post). Hooks are plain Node, so no `jq`/`xargs` needed on Windows. Try it: ask Claude to edit `frontend/tars-ui/dist/index.html` — it is refused. See them with `/hooks`.

## 7. MCP: `tars-sql`
- Registered in `.mcp.json` (stdio, `node tools/mcp/tars-sql/server.mjs`). First run: `cd tools/mcp/tars-sql; npm install`, and once `sqlcmd -S "localhost\MSSQLSERVER01" -E -C -b -i database\mcp-reader.sql`. Approve the server when Claude Code asks; check with `/mcp`.
- Tools: `tars_sql_info`, `tars_sql_list_tables`, `tars_sql_describe_table`, `tars_sql_query`, `tars_ticket`, `tars_ticket_stats` (all read-only).
- Safety: pinned to `localhost\MSSQLSERVER01` / `SupportAgentDb` over shared memory; Windows auth; queries run as `tars_mcp_reader` (SELECT only, DENY on `Projects.TestPassword` and `SupportTickets.ReporterAuthTokenEnc`); Authorization/Cookie/AuthToken headers, Bearer tokens and JWTs are masked in results. No write tool exists on purpose.

## 8. Modes and slash commands worth using here
- **Plan mode** (Shift+Tab) before multi-file work; default mode otherwise.
- `/memory` (loaded rules) · `/agents` · `/hooks` · `/mcp` · `/context` · `/compact` · `/clear` between unrelated tasks · `/rewind` to undo a wrong turn · `/model` · `/resume` · `/init` is **not** needed (CLAUDE.md is hand-written).

## 9. AI-DLC steps and the files that show them
Plan → `docs/sdd/specs/`, `PLAN.md` · Design → `docs/sdd/API.md`, `FLOW_AND_UX_PLAN.md`, `DESIGN.md` · Setup → `database/schema.sql`, `TASKS.md` · Build → code + hooks · Test → `tars-ui-check`, builds, `tars-sql` · Review → subagents · Maintain → `CHANGELOG.md`, `DECISIONS.md`. Details: [add/AI-DRIVEN-DEVELOPMENT.md](add/AI-DRIVEN-DEVELOPMENT.md).

## 10. Quick self-check
1. `/memory` shows CLAUDE.md and the rules.
2. `/agents`, `/hooks`, `/mcp` show 3 agents, 3 hooks, 1 MCP server.
3. Ask Claude to edit a file under `dist/` → refused by `guard-generated.mjs`.
4. Ask "how many tickets are AwaitingFix?" → answered with `tars_ticket_stats`.
