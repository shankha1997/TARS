<div align="center">

<img src="docs/brand/tars-logo.svg" width="96" alt="TARS logo: a red speech bubble with a T and an AI spark">

# TARS

**AI support for HRMS applications: BRD/PRD-aware triage, automatic bug reproduction and verified fixes.**

</div>

HRMS users report issues from a header button. TARS matches the page to a **module**, retrieves that module's **BRD/PRD** rules (RAG), and triages the issue with Gemini into **Expected behaviour**, **Change request** or **Bug**. It **reproduces read-only bugs with Playwright** (auto-login with the project's test account or the reporter's session) and drives the fix through developer and reporter confirmation by email.

```
backend/Tars.Api/       ASP.NET Core Web API (.NET 10) — Controllers · Data · Models · Services · Workers
frontend/tars-ui/       Angular 22 standalone SPA, Sushi design system (light + dark)
database/               schema.sql (idempotent DDL, no seed) · mcp-reader.sql (read-only MCP user)
hrms-integration-kit/   Drop-in files for your Angular HRMS + INTEGRATION.md
tools/mcp/tars-sql/     Read-only SQL Server MCP server for Claude Code
docs/                   sdd/ (spec-driven) · add/ (AI-driven) · FLOW_AND_UX_PLAN · DESIGN · CLAUDE-CODE-SETUP · brand · samples
.claude/                hooks · rules · skills · subagents for Claude Code
CLAUDE.md               Project memory for Claude Code — start here when working with AI
```

## Prerequisites
| Tool | Version |
|---|---|
| SQL Server | 2019 / 2022 / 2025, named instance `MSSQLSERVER01`, `sqlcmd` on PATH |
| .NET SDK | 10.0 |
| Node.js / npm | Node 20.19+ / npm 10+ |
| Gemini API key | https://aistudio.google.com/apikey (or `MockGemini: true` to work offline) |

## 1. Database
```powershell
sqlcmd -S "localhost\MSSQLSERVER01" -E -C -b -i database\schema.sql
sqlcmd -S "localhost\MSSQLSERVER01" -E -C -b -i database\mcp-reader.sql   # optional: read-only user for the MCP server
```
Tables start empty. The schema script is idempotent: on an existing `SupportAgentDb` it only adds missing tables and columns.

## 2. Configure the API (`backend/Tars.Api/appsettings.json`)
| Key | Purpose |
|---|---|
| `ConnectionStrings:DefaultConnection` | SQL Server connection |
| `Gemini:ApiKey` | Gemini key — keep it in user-secrets. `MockGemini: true` (or an empty key) = deterministic local triage/embeddings |
| `Gemini:TriageModel` / `FallbackModels` | Multimodal triage with retry on 429/503 and fallback |
| `Gemini:EmbeddingModel` / `EmbeddingDimensions` | `gemini-embedding-001`, 768-d vectors per chunk |
| `Mail:Enabled` | `false` writes emails to `logs/emails/`; `true` sends via Gmail SMTP and polls IMAP |
| `App:ApiBaseUrl` / `FrontendBaseUrl` | Used in email links |
| `App:HmacSecret` | Signs reporter "Yes, it works / Still broken" links — random 32+ chars |
| `App:AllowedCorsOrigins` | Support UI and HRMS origins (any localhost origin is always allowed) |
| `App:MaskAuthHeadersInCurl` | Replace `Authorization`/`Cookie` values in captured cURLs |

**Secrets never go in `appsettings.json`.** In the repository, `Gemini:ApiKey`, `Mail:AgentEmail`, `Mail:AppPassword` and `App:HmacSecret` are blank. Set them once per machine with `dotnet user-secrets`. They are stored in `%APPDATA%\Microsoft\UserSecrets\<UserSecretsId>\secrets.json`, outside the repo. `Program.cs` loads them in every environment, and environment variables (`Gemini__ApiKey`, `Mail__AppPassword`, …) still take priority over them:
```powershell
dotnet user-secrets set "Gemini:ApiKey" "<key>" --project backend\Tars.Api
dotnet user-secrets set "Mail:AgentEmail" "<agent mailbox>@gmail.com" --project backend\Tars.Api
dotnet user-secrets set "Mail:AppPassword" "<16-char app password>" --project backend\Tars.Api
dotnet user-secrets set "App:HmacSecret" "<random 32+ chars>" --project backend\Tars.Api
```
If one is missing, the API still starts but falls back: no Gemini key means mock triage, and no mail credentials means emails are only written to `logs/emails/`.
Gmail: enable 2-Step Verification, create an App Password, enable IMAP. Developers reply to bug emails keeping `[SUP-XXXX]` in the subject; replies are classified as Fixed / NeedInfo / WontFix and "Fixed" triggers a Playwright retest.

## 3. Playwright Chromium (once)
```powershell
dotnet build backend\Tars.Api
powershell -ExecutionPolicy Bypass -File backend\Tars.Api\bin\Debug\net10.0\playwright.ps1 install chromium
```

## 4. Run
```powershell
dotnet run --project backend\Tars.Api          # http://localhost:5055  · Swagger /swagger
cd frontend\tars-ui; npm install; npm start   # http://localhost:4200
```
Another port: `npx ng serve --port 4201` and set `App:FrontendBaseUrl`. Another API address: set `window.TARS_API_URL` in `src/index.html`.

## 5. First-run setup in the UI
1. **Teams & Leads** — a team with a lead (change requests, escalations) and members (bugs).
2. **Project Master** — HRMS code, base URL, team, test login for Playwright.
3. **Modules & BRDs** — route patterns (`/hr/leave-apply`, `/hr/employee/*/profile`) and each module's BRD/PRD (`.pdf .docx .md .txt`). Try `docs/samples/sample-hrms-leave-brd.md`.
4. **HRMS API & Kit** — copy the snippets or **Send test issue**.
5. **Support Tickets** — watch tickets move through the lifecycle live.

The UI follows your OS theme; switch light/dark with the moon/sun button in the top bar.

## 6. Connect the HRMS
Follow [`hrms-integration-kit/INTEGRATION.md`](hrms-integration-kit/INTEGRATION.md): copy the two `.ts` files, register `supportCaptureInterceptor` last, exclude the TARS API from your JWT interceptor, add `<app-support-header-widget projectCode="HRMS" />` to the header, allow the HRMS origin in `App:AllowedCorsOrigins`.
```
POST http://localhost:5055/api/hrms/issues  →  202 { ticketId, ticketCode, status, trackingUrl }
```

## How tickets flow
| Triage | What happens |
|---|---|
| Expected behaviour | Closed; the reporter is emailed the BRD rule |
| Change request | Routed; the team lead is emailed |
| Bug, read-only | Playwright reproduces it and captures cURL + screenshot → `AwaitingFix` (team emailed) or `NeedsMoreInfo`. "Fixed" reply → retest → Closed or Escalated |
| Bug, write/destructive | Never replayed live. Captured cURL + BRD rule go to the team with a `/dev-verify/{code}` link → reporter's 2-click confirmation closes or escalates |

Full state machine: [docs/FLOW_AND_UX_PLAN.md](docs/FLOW_AND_UX_PLAN.md). API contract: [docs/sdd/API.md](docs/sdd/API.md).

## Working on TARS with Claude Code
TARS is built **spec-first** ([docs/sdd](docs/sdd/README.md)) with an **AI-driven** workflow ([docs/add](docs/add/AI-DRIVEN-DEVELOPMENT.md)):
- `CLAUDE.md` + `.claude/rules/` — always-on conventions.
- Skills: `/tars-feature`, `tars-api-endpoint`, `tars-ui-check`, `tars-ticket-debug`.
- Subagents: `code-reviewer`, `security-reviewer`, `ui-reviewer`.
- Hooks: block edits to generated files and dangerous commands; validate every edit against the Sushi tokens.
- MCP: `tars-sql` (read-only SQL Server). First time: `cd tools\mcp\tars-sql; npm install`.

Details: [docs/CLAUDE-CODE-SETUP.md](docs/CLAUDE-CODE-SETUP.md).

## Build verification
```powershell
dotnet build backend\Tars.Api
cd frontend\tars-ui; npm run build
```
