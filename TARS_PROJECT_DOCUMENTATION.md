# TARS — Complete Project Architecture & File Reference

> **Purpose of this document:** Self-contained, verified architectural and file-by-file reference for the **TARS** repository (`d:\Projects\TARS`), covering all **212 source, config, database, doc, tooling, test, and kit files**. It is structured so it can be pasted directly into **Gemini** as authoritative codebase context when authoring implementation, refactor, or integration prompts.

---

## 1. Quick-Start Context Block for Gemini Prompts

**Product Identity:** **TARS** (evolved from internal names *SupportAgent* → *Ethan* → *TARS*) is an AI-powered support, BRD/PRD retrieval (RAG), automated QA reproduction, and in-app guidance platform that sits alongside enterprise HRMS web applications (primarily Angular SPAs).

**Core Capabilities:**
1. **Embedded HRMS Help Assistant (Self-Service RAG + Streaming + Document & Image Delivery):**
   - Users inside the HRMS click a header **Help** button (`SupportHeaderWidgetComponent`) to open a streamed Q&A assistant (`POST /api/hrms/knowledge/ask/stream` via SSE, fallback `POST /api/hrms/knowledge/ask`).
   - Searches across all indexed BRD/SOP/PRD documents of the HRMS project using **Qdrant** hybrid vector search (`gemini` 768-d + `mock` 256-d named Cosine vectors) with automatic fallback to in-memory SQL lexical scoring (`MockEmbed`), strict score gating (`MinScore`), multi-turn conversation anchoring, typo tolerance (`QuerySpelling`), and procedure stitching (`WithSectionFamilyAsync`).
   - Returns structured answers, numbered steps, extracted document diagrams/screenshots (`ModuleDocImages` via 30-min signed URLs `GET /api/hrms/doc-images/{token}`), or exact original uploaded files (`ModuleDocumentFiles` via 15-min signed URLs `GET /api/hrms/documents/{token}`).
   - Strictly refuses out-of-scope questions, coding/general prompts, prompt injections, and direct action execution requests (`execute_action` / `action_status`).
2. **In-App Bug Intake & Telemetry Capture:**
   - When the help assistant cannot resolve the issue (or user clicks **Report a bug**), the kit (`support-capture.interceptor.ts` + `support-header-widget.component.ts`) captures route, page URL, active dialog metadata (`pageContext`), last 10 HTTP API calls as cURL, last 20 console errors, last 50 user-journey steps (`__tarsJourney`), optional pasted screenshot, and optional encrypted user session (JWT + `localStorage`/`sessionStorage` snapshot) and submits `POST /api/hrms/issues` (`202 Accepted`).
3. **Multimodal AI Triage & Track Routing:**
   - Background worker (`SupportTriageWorker` reading `TicketJobQueue`) matches the target module (`ModuleNameMatcher` + route wildcards), retrieves Top-5 BRD chunks with `[Document · Section · p. X–Y]` citations, attaches the screenshot, and calls Gemini (`TriageAsync`) to classify into one of 4 tracks:
     - `ExpectedBehavior` → emails rule explanation to reporter, closes (`ExpectedBehaviorClosed`).
     - `ChangeRequest` → emails `Team.LeadEmail`, closes routing (`ChangeRequestRouted`).
     - `SupportTool` → checks if the TARS widget itself stalled/errored; runs a read-only page health check; closes as `SupportToolIssue` (or upgrades to `Bug` if the underlying page fails).
     - `Bug` → splits into `ReadOnly` (automated Playwright reproduction) or `WriteDestructive` (deterministic `JourneyAnalyzer.FindFailedWrite` capture or pre-write read-only check; **never replays writes on live HRMS**).
4. **Automated Read-Only QA Reproduction & Closed-Loop Verification:**
   - `PlaywrightRunnerService` launches headless Chromium, injects the reporter's session snapshot/headers (or falls back to Project Master test login), replays only safe read-only steps (`WriteControlRx` clicks are blocked), captures console/network/empty-list failures + per-step screenshots + cURL, and emails developers (`EmailService`).
   - Developer replies via IMAP (`EmailPollingWorker` + `ClassifyReplyAsync`) trigger automatic retests (`Fixed` → `RetestQueued` → `Retesting` → `Closed` or `Escalated`), info requests (`NeedInfo` → `NeedsMoreInfo`), or `WontFix`.
   - Write/destructive bugs are confirmed by developers on `/dev-verify/{code}` (`POST /api/tickets/{code}/dev-confirm`), then confirmed by the reporter via HMAC-signed 2-click email links (`GET /api/tickets/{code}/user-confirm`) or UI recording (`POST /api/tickets/{code}/reporter-confirm`).

---

## 2. Architecture, Runtime Topology & Tech Stack

| Layer | Technology / Details | Runtime Endpoint / Target |
|---|---|---|
| **Backend API** | ASP.NET Core Web API (`.NET 10.0`), C#, Controllers, Dapper `2.1.100`, `Microsoft.Data.SqlClient` `8.0.0`, `Swashbuckle.AspNetCore` `11.0.1` | `http://localhost:5055` (`/swagger` at root `/`) |
| **Database** | SQL Server 2019+ (`localhost\MSSQLSERVER01`, DB `SupportAgentDb`), **11 tables**, idempotent `database/schema.sql`, zero stored procs | `Server=localhost\MSSQLSERVER01;Database=SupportAgentDb` |
| **Vector Store (Optional)** | Qdrant (`qdrant/qdrant:latest` via `docker-compose.yml`), collection `tars_brd_chunks`, named Cosine vectors: `gemini` (`768-d`) & `mock` (`256-d`) | `http://localhost:6333` (`Qdrant:Enabled` defaults `false` in `appsettings.json`, falling back cleanly to SQL) |
| **AI Provider** | Google Gemini REST API (`generativelanguage.googleapis.com/v1beta/models/`) via `GeminiClientService` (`MockGemini` offline mode built-in) | Exactly **6 approved AI touchpoints** |
| **Browser Automation** | `Microsoft.Playwright` `1.65.1` (headless Chromium singleton behind `SemaphoreSlim`) | Targets configured `Projects.BaseUrl` (read-only!) |
| **Document Ingestion** | `PdfPig` `0.1.16` + `DocumentFormat.OpenXml` `3.5.1` + custom text/OCR/image extraction pipeline (`Services/Brd/`) | Supports `.pdf` (text + scanned/garbled OCR), `.docx`, `.md`, `.txt` (≤ 30 MB server / ≤ 25 MB dropzone UI) |
| **Email Transport** | `MailKit` `5.0.0` SMTP (`587` StartTls) & IMAP (`993` SslOnConnect) + disk HTML fallback in `backend/Tars.Api/logs/emails/` | `smtp.gmail.com:587` / `imap.gmail.com:993` |
| **Admin SPA** | Angular `^22.3.0` standalone components, signals, zoneless change detection, `OnPush`, reactive forms, custom Sushi CSS design tokens (no UI library) | `http://localhost:4200` (`.claude/launch.json`) |
| **HRMS Drop-in Kit** | 2 standalone TypeScript files (`support-capture.interceptor.ts`, `support-header-widget.component.ts`, Angular 15+ compatible) | Embedded inside host HRMS Angular app |
| **Dev Tooling & MCP** | Claude Code config (`.claude/` hooks/rules/skills/agents) + Node stdio MCP server `tars-sql` backed by PowerShell + SQL user `tars_mcp_reader` | Local shared memory `lpc:localhost\MSSQLSERVER01` |

---

## 3. Database Schema (`database/schema.sql`) — 11 Tables

All persistence uses raw parameterized T-SQL via Dapper (`IDbConnectionFactory`); there are zero stored procedures and no EF Core migrations.

| # | Table | PK | Key Columns | Foreign Keys / Relationships | Indexes |
|---|---|---|---|---|---|
| 1 | `dbo.Teams` | `TeamId` (`INT IDENTITY`) | `TeamName`, `LeadName`, `LeadEmail`, `CreatedAt` | Parent of `TeamMembers`, `Projects` | `PK_Teams` |
| 2 | `dbo.TeamMembers` | `MemberId` (`INT IDENTITY`) | `TeamId`, `MemberName`, `Email`, `Role` (`'Developer'`) | FK → `Teams(TeamId) ON DELETE CASCADE` | `IX_TeamMembers_Team` |
| 3 | `dbo.Projects` | `ProjectId` (`INT IDENTITY`) | `ProjectCode` (`UNIQUE`), `ProjectName`, `BaseUrl`, `LoginUrl`, `TestUsername`, **`TestPassword`** *(denied to MCP)*, `AuthStorageStatePath`, `TeamId`, `IsActive`, `CreatedAt`, `UpdatedAt` | FK → `Teams(TeamId)` (no cascade; `TeamRepository.DeleteAsync` nulls `TeamId`) | `UQ_Projects_Code` |
| 4 | `dbo.ProjectModules` | `ModuleId` (`INT IDENTITY`) | `ProjectId`, `ModuleName`, `RoutePattern`, `BrdFileName`, `ChunkCount`, `UploadedAt`, `BrdPageCount`, `BrdOcrPages` | FK → `Projects(ProjectId) ON DELETE CASCADE` | `IX_ProjectModules_Project` |
| 5 | `dbo.ModuleDocChunks` | `ChunkId` (`INT IDENTITY`) | `ModuleId`, `ChunkIndex`, `SectionTitle`, `ChunkText`, `StartPage`, `EndPage`, `DocumentName`, `ImageIdsJson` *(note: legacy `EmbeddingJson` column is explicitly dropped by `schema.sql`)* | FK → `ProjectModules(ModuleId) ON DELETE CASCADE` | `IX_ModuleDocChunks_Module`, `IX_ModuleDocChunks_Document(ModuleId, DocumentName)` |
| 6 | `dbo.ModuleDocImages` | `ImageId` (`INT IDENTITY`) | `ModuleId`, `DocumentName`, `PageNumber`, `FigureOrder`, `SectionTitle`, `SectionFamily`, `Caption`, `ContentType`, `Width`, `Height`, `Sha256` (`CHAR(64)`), `Content` (`VARBINARY(MAX)`), `UploadedAt` | FK → `ProjectModules(ModuleId) ON DELETE CASCADE` | `IX_ModuleDocImages_Module_Doc`, `IX_ModuleDocImages_Family` |
| 7 | `dbo.SupportTickets` | `TicketId` (`INT IDENTITY`) | `TicketCode` (`SUP-1001`+, `UNIQUE`), `ProjectId`, `ModuleId`, `ModuleName`, `RoutePath`, `PageUrl`, `ReporterEmail`, `ReporterRole`, `Description`, `UserScreenshotPath`, `ConsoleErrorsJson`, `TriageType`, `ActionType`, `Status`, `ViolatedBrdRule`, `UserExplanation`, `ReproPlanJson`, `CapturedCurl`, `ResponsePreview`, `RecentApiCallsJson`, `EmailMessageId`, `DevFixNote`, **`ReporterAuthTokenEnc`** *(DPAPI DataProtection; denied to MCP)*, `ReporterAuthTokenKey`, `ReporterAuthTokenStorage`, `ReporterAuthTokenExpiresAt`, `PageContextJson`, `UserJourneyJson`, `CreatedAt`, `UpdatedAt` | FK → `Projects(ProjectId)`; FK → `ProjectModules(ModuleId)` (`ModuleRepository.DeleteAsync` nulls `ModuleId`) | `UQ_SupportTickets_Code`, `IX_SupportTickets_Status`, `IX_SupportTickets_Project`, `IX_SupportTickets_MessageId` |
| 8 | `dbo.VerificationRuns` | `RunId` (`INT IDENTITY`) | `TicketId`, `RunType` (`Initial\|Retest\|Rerun\|HrmsCapture\|SupportCheck\|DevConfirm\|DevNotBug\|ReporterConfirm`), `Passed`, `Summary`, `ConsoleErrors`, `ApiCurl`, `ResponsePreview`, `ScreenshotPath`, `StepsJson`, `ExecutedAt` | FK → `SupportTickets(TicketId) ON DELETE CASCADE` | `IX_VerificationRuns_Ticket` |
| 9 | `dbo.KnowledgeQueries` | `QueryId` (`INT IDENTITY`) | `ProjectId`, `ModuleName`, `RoutePath`, `Question`, `Answered`, `OutOfScope`, `Reason`, `Intent`, `Answer`, `SourcesJson`, `TopScore`, `Mode` (`gemini\|mock`), `ReporterEmail`, `CreatedAt` | FK → `Projects(ProjectId) ON DELETE CASCADE` | `IX_KnowledgeQueries_Project(ProjectId, CreatedAt DESC)` |
| 10 | `dbo.BrdUploads` | `UploadId` (`INT IDENTITY`) | `ModuleId`, `FileName`, `FileSizeBytes`, `Status` (`Indexed\|Failed`), `Error`, `PageCount`, `OcrPages`, `SkippedPages`, `ChunkCount`, `EmbeddingMode`, `WarningsJson`, `UploadedAt` | FK → `ProjectModules(ModuleId) ON DELETE CASCADE` | `IX_BrdUploads_Module(ModuleId, UploadedAt DESC)` |
| 11 | `dbo.ModuleDocumentFiles` | `FileId` (`INT IDENTITY`) | `ModuleId`, `FileName`, `ContentType`, `SizeBytes`, `Sha256`, `Content` (`VARBINARY(MAX)`), `UploadedAt` | FK → `ProjectModules(ModuleId) ON DELETE CASCADE` | `UQ_ModuleDocumentFiles_Module_File(ModuleId, FileName)` |

**SQL MCP Security (`database/mcp-reader.sql`):** Login-less user `tars_mcp_reader` is a member of `db_datareader` with explicit `DENY SELECT` on `dbo.Projects(TestPassword)` and `dbo.SupportTickets(ReporterAuthTokenEnc)`.

---

## 4. Complete API & Streaming Surface

Authentication note: **There is currently no admin login / JWT middleware in `Program.cs`.** Protection relies on CORS (`AllowedCorsOrigins` + loopback/`.localhost`), per-IP fixed-window rate limiters (`knowledge`: 20/min; `doc-images`: 120/min), Data Protection token encryption, HMAC-SHA256 links, and IMAP sender allow-listing.

| Method & Route | Controller | Request / Query | Response / Side Effects |
|---|---|---|---|
| `GET /` | `Program.cs` | — | Redirects to `/swagger` (excluded from OpenAPI) |
| `GET /api/dashboard/summary` | `DashboardController` | — | `200` `DashboardSummaryDto` (entity counts, `ticketsByStatus`, `mockGemini`, `mailEnabled`) |
| `GET /api/hrms/modules` | `HrmsIssuesController` | `?projectCode=` | `200` `HrmsModuleDto[]` (`moduleName`, `routePattern`); `400`/`404`/`409` |
| `POST /api/hrms/issues` | `HrmsIssuesController` | `HrmsIssueDto` (max `30 MB`) | `202` `HrmsIssueAcceptedDto` + `Location`; saves screenshot (≤10 MB), encrypts token+storage, creates ticket `New`, enqueues `InitialTriage` |
| `POST /api/hrms/knowledge/ask` | `KnowledgeController` | `KnowledgeAskDto` (rate limit `knowledge`) | `200` `KnowledgeAnswerDto`; `400`/`404`/`409`/`429`; logs to `KnowledgeQueries` |
| `POST /api/hrms/knowledge/ask/stream` | `KnowledgeController` | `KnowledgeAskDto` (rate limit `knowledge`) | `200 text/event-stream` (`status`, `delta`, `step`, `reset`, `done`, `error`); pre-stream errors return JSON `400`/`404`/`409`/`429` |
| `GET /api/hrms/documents/{token}` | `HrmsDocumentsController` | Signed 15-min token (`knowledge` limit) | `200` binary file (`inline`, `private, no-store`); `404` invalid/missing; `410` expired; `429` |
| `GET /api/hrms/doc-images/{token}` | `HrmsDocumentsController` | Signed 30-min token (`doc-images` limit, 120/min) | `200` PNG/JPEG bytes (`private, max-age=900`); `404` invalid; `410` expired; `429` |
| `GET /api/projects`, `/{projectId}` | `ProjectsController` | — | `200` `ProjectDto` (masks `TestPassword` as `hasPassword`; computes `effectiveAuthStatePath` & `authStateExists`) |
| `POST`, `PUT`, `DELETE /api/projects/{projectId?}` | `ProjectsController` | `ProjectUpsertDto` | `201`/`200`/`204`/`400`/`404`/`409`; `DELETE` cascades SQL + invalidates cache + deletes Qdrant points |
| `POST /api/projects/{projectId}/qdrant/sync` | `ProjectsController` | — | `200` `QdrantSyncResultDto`; `404` missing project; `409` if `Qdrant:Enabled=false` |
| `GET`, `POST`, `PUT`, `DELETE /api/teams/...` | `TeamsController` | `TeamUpsertDto`, `MemberCreateDto` | Full CRUD on `Teams` + `POST/DELETE /api/teams/{teamId}/members/{memberId?}` (`409` duplicate email) |
| `GET /api/projects/{projectId}/brd-uploads` | `ModulesController` | `?moduleId=` | `200` `BrdUploadLogDto[]` with computed `isCurrent` / `isReplaced` |
| `GET /api/projects/{projectId}/modules` | `ModulesController` | — | `200` `ProjectModule[]` hydrated with `documents[]` & `hasFile` |
| `POST`, `PUT`, `DELETE /api/projects/{projectId}/modules/{moduleId?}` | `ModulesController` | `ModuleUpsertDto` | `201`/`200`/`204`/`409`; updates `ProjectSearchMetaCache` and syncs/deletes Qdrant `moduleName` |
| `POST /api/modules/{moduleId}/brd` | `ModulesController` | `multipart/form-data` `file` (max `30 MB`) | `200` `BrdUploadResultDto`; reads PDF/DOCX/MD/TXT, OCRs, extracts images, chunks, embeds, saves SQL + Qdrant + `BrdUploads` |
| `DELETE /api/modules/{moduleId}/documents` | `ModulesController` | `?fileName=` | `204`/`400`/`404`; removes chunks, images, stored file, updates Qdrant & search cache |
| `GET /api/modules/{moduleId}/chunks` | `ModulesController` | — | `200` `ChunkDto[]` |
| `POST /api/modules/qdrant/sync` | `ModulesController` | — | `200` `QdrantSyncResultDto` across all projects (`409` if Qdrant disabled) |
| `POST /api/projects/{projectId}/reindex-documents` | `ModulesController` | — | `200` `ReindexDocumentsResultDto` (re-indexes from `ModuleDocumentFiles` to extract images / refresh Qdrant) |
| `POST /api/modules/{moduleId}/reindex-documents` | `ModulesController` | — | `200` `ReindexDocumentsResultDto` for one module |
| `GET /api/tickets`, `/{ticketCode}` | `TicketsController` | `?projectId=&status=` | `200` `TicketSummaryDto[]` (TOP 500) / `TicketDetailDto` (parsed JSONs, asset URLs, `runs[]`, `devVerifyUrl`) |
| `POST /api/tickets/{ticketCode}/dev-confirm` | `TicketsController` | `DevConfirmDto` (`outcome`: `fixed\|notBug`) | `200` `{ ticketCode, status, reporterEmailed }`; `notBug` closes as `ExpectedBehaviorClosed`; `fixed` (write track) moves to `PendingUserConfirm` |
| `POST /api/tickets/{ticketCode}/reporter-confirm` | `TicketsController` | `ReporterConfirmDto` (`fixed\|broken`) | `200` `{ ticketCode, status }`; requires `PendingUserConfirm`; moves to `Closed` or `Escalated` |
| `GET /api/tickets/{ticketCode}/user-confirm` | `TicketsController` | `?outcome=fixed\|broken&sig=...` | `200`/`400`/`404` `text/html`; HMAC-SHA256 verified |
| `POST /api/tickets/{ticketCode}/rerun` | `TicketsController` | — | `202` `{ ticketCode, status: "Queued" }`; `409` if in-flight or `PendingUserConfirm` |
| `POST /api/tickets/{ticketCode}/simulate-dev-reply` | `TicketsController` | `SimulateReplyDto` | `200` `SimulateReplyResultDto`; bugs only; runs `HandleDevReplyAsync` |

---

## 5. AI Design (6 Touchpoints) & Ticket State Machine

### 5.1 Exactly 6 Approved AI Touchpoints (`GeminiClientService.cs`)
1. **`EmbedDocumentsAsync`**: `models/gemini-embedding-001:batchEmbedContents` (`RETRIEVAL_DOCUMENT`, 768-d, batch 100, 150s budget, up to 4 attempts, fallback 256-d `MockEmbed` FNV-1a).
2. **`EmbedQueryAsync` / `EmbedQueriesAsync`**: `:batchEmbedContents` (`RETRIEVAL_QUERY`, 768-d, fast fallback to `MockEmbed` when Gemini fails).
3. **`TriageAsync`**: Multimodal `:generateContent` (`TriageModel` `gemini-3.8-flash` → `FallbackModels`), attaches reporter screenshot `inlineData`, 10s transient retry, returns JSON (`triageType`, `actionType`, `violatedBrdRule`, `userExplanation`, `reproSteps[]`), deterministic `MockTriage` fallback + `Normalize()` safety overrides.
4. **`ClassifyReplyAsync`**: `:generateContent` (`EmailClassifierModel` `gemini-3.5-flash-lite` → fallbacks), returns `Fixed` / `NeedInfo` / `WontFix` + regex `MockClassify` fallback.
5. **`OcrPdfPagesAsync`**: Multimodal PDF `:generateContent` (`OcrModel` → `EmailClassifierModel` → fallbacks), 4 pages/request mini-PDFs, ≤40 pages/upload, ≤15 MB/batch (`OcrMaxBatchBytes`).
6. **`AnswerFromDocumentsAsync`**: `:generateContent` or `:streamGenerateContent?alt=sse` (ordered fast-first: `AnswerModel` / `EmailClassifierModel` → lite fallbacks → non-lite fallbacks → `TriageModel`, 10s per model / 25s overall budget), JSON schema `{intent, inScope, answer, steps[], usedSources[], documents[], images[]}` with incremental `GuideJsonPeek` streaming and section-passage fallback (`≤4000` chars).

Any HTTP 429 response containing `"PerDay"` immediately parks that model in `ExhaustedUntil` for **15 minutes**.

### 5.2 Ticket Statuses (`TicketStatus` — 16 Constants)
- **In-flight (`IN_FLIGHT_STATUSES` in UI):** `New`, `Analyzing`, `Reproducing`, `RetestQueued`, `Retesting`
- **Waiting / Actionable:** `AwaitingFix`, `PendingUserConfirm`, `NeedsMoreInfo`, `Escalated`, `Error`
- **Terminal (`TicketStatus.Terminal`, triggers automatic `ReporterAuthToken*` purge):** `ExpectedBehaviorClosed`, `ChangeRequestRouted`, `Closed`, `NoIssueFound`, `WontFix`, `SupportToolIssue`

---

## 6. Complete File-by-File Inventory & Role Reference (212 Files)

> All paths are relative to `d:\Projects\TARS`.

### 6.1 Root Configuration & Top-Level Documentation (8 files)

| File | Role | Key Details & Relationships |
|---|---|---|
| `.gitignore` | Git exclusion policy | Ignores build artifacts (`**/bin/`, `**/obj/`, `frontend/**/dist/`, `.angular/`, `node_modules/`), sensitive runtime folders (`backend/**/logs/`, `auth/`, `keys/`, `wwwroot/screenshots/*` keeping `.gitkeep`), local overrides (`appsettings.*.local.json`, `.claude/settings.local.json`, `.env*`), and IDE cache folders. |
| `.mcp.json` | MCP client server manifest | Registers stdio MCP server `tars-sql` launched via `node tools/mcp/tars-sql/server.mjs` (referenced by Claude Code `.claude/settings.json`). |
| `CLAUDE.md` | Authoritative project memory & conventions | Defines the **10 Golden Rules**, layout map, SQL/dotnet/npm run commands, tech stack summary, SDD workflow (`API.md` → Controller → Service → Data → UI), Sushi frontend conventions, and legacy compatibility constraints (`SupportAgentDb`, Data Protection app name `SupportAgent`, protector `SupportAgent.ReporterToken.v1`, `UserSecretsId` `ethan-api-...`). |
| `README.md` | Developer onboarding & quickstart | Documents prerequisites (SQL Server 2019+ `MSSQLSERVER01`, .NET 10 SDK, Node `20.19+`, Gemini API key), `sqlcmd` DB setup, `dotnet user-secrets` configuration (Gemini key, Gmail app password, HMAC secret), Playwright Chromium install, running API (`:5055`) + UI (`:4200`), and initial admin flow. |
| `docker-compose.yml` | Local vector DB infrastructure | Defines container `tars-qdrant` (`qdrant/qdrant:latest`, host port `6333:6333`, persistent named volume `qdrant_storage:/qdrant/storage`). |
| `AGENT_TICKET_TRACKER_DOCS.md` | Prior exhaustive technical documentation | Older 1,264-line reference snapshot (predates Qdrant migration, `ProjectSearchMetaCache`, `ModuleDocImages`, `/doc-images/{token}`, `/reindex-documents`, and removal of `ModuleDocChunks.EmbeddingJson`; contains legacy `TARS-api-...` note in text—prefer `backend/Tars.Api/Tars.Api.csproj` for truth). |
| `TOKEN_AND_VECTOR_AUDIT.md` | Gemini token & RAG scaling audit | 276-line analysis of token billing across all Gemini touchpoints (bounding inputs, prefix caching above 1,024 tokens, `usageMetadata` capture) and vector storage/scan bottlenecks prior to Qdrant adoption. |
| `utputFormat` | Stray CLI capture artifact | 6-line captured HTTP `415 Unsupported Media Type` Kestrel response from `Mon, 30 Nov 2026`; leftover shell redirection typo (`>utputFormat`), unused by runtime code. |

---

### 6.2 `.claude/` Tooling, Hooks, Rules, Skills & Subagents (17 files)

| File | Role | Key Details & Relationships |
|---|---|---|
| `.claude/launch.json` | Local dev server launcher config | Defines `tars-api` (`dotnet run --project backend/Tars.Api`, port `5055`) and `tars-ui` (`npx ng serve --port 4200` in `frontend/tars-ui`, port `4200`; note `CLAUDE.md` mentions `4210` for secondary previews). |
| `.claude/settings.json` | Claude Code hooks & MCP wiring | Binds PreToolUse (`guard-generated.mjs` on file edits; `guard-bash.mjs` on Bash/PowerShell), PostToolUse (`validate-edited.mjs` on edits), and enables `tars-sql` from `.mcp.json`. |
| `.claude/agents/code-reviewer.md` | Read-only Sonnet code review agent | Audits diff correctness, ticket state transitions, API contracts (`API.md` ↔ `Controllers` ↔ `api.service.ts`), Dapper parameterization, null handling, and doc sync (`TASKS`/`DECISIONS`/`CHANGELOG`). |
| `.claude/agents/security-reviewer.md` | Read-only Opus security review agent | Audits secret hygiene, DPAPI reporter JWT storage/purging, read-only Playwright enforcement, HMAC signature checks, file upload validation, SQLi/XSS/prompt injection guards, and `tars-sql` read-only safety. |
| `.claude/agents/ui-reviewer.md` | Read-only Sonnet UI review agent | Audits Sushi tokens, light/dark parity, single-scrollbar layout, `td.fill` truncation, button hierarchy, Angular template whitespace/class collisions, empty/skeleton/error states, and accessibility. |
| `.claude/hooks/guard-bash.mjs` | Pre-execution shell guardrail | Blocks destructive filesystem deletes, SQL `DROP`/`TRUNCATE`/`DELETE` without `WHERE`, `git reset --hard`/`clean -f`/`push --force`, `dotnet user-secrets list/clear`, exfiltration of `appsettings.json`, and `sqlcmd` without `MSSQLSERVER01`. |
| `.claude/hooks/guard-generated.mjs` | Pre-edit path protection hook | Blocks edits to `node_modules/`, `package-lock.json`, `frontend/*/(dist|.angular)/`, and `backend/*/(bin|obj|keys|auth|wwwroot/screenshots)/`. |
| `.claude/hooks/validate-edited.mjs` | Post-edit static validator | Validates JSON syntax, rejects raw hex/`rgb()`/`Inter` in `frontend/*/src/app/**/*` (unless annotated `theme-color`/`token-ok`), scans for typed secrets (Gemini keys, Gmail passwords, private keys, JWTs), and runs `node --check` on `.js/.mjs/.cjs`. |
| `.claude/rules/01-workflow.md` | Process rulebook | Enforces SDD specs first, multi-file plans before execution, clarifying questions when ambiguous, small verifiable steps, honest reporting, and changelog/decision updates. |
| `.claude/rules/02-guardrails.md` | Safety & integrity rules | Re-states secret hygiene, DB target (`localhost\MSSQLSERVER01`/`SupportAgentDb`), read-only Playwright invariant, mandatory build+browser verification, no unapproved dependencies, and prompt-injection isolation. |
| `.claude/rules/03-frontend-style.md` | Scoped frontend conventions | Applies to `frontend/**/*.{ts,html,scss}`: Sushi tokens only, `btn-primary` hierarchy, light+dark themes, `.content` single scroll container, `td.fill`, Angular whitespace & global utility class rules, `OnPush`/signals/`ApiService`. |
| `.claude/rules/04-backend-style.md` | Scoped backend conventions | Applies to `backend/**/*.{cs,csproj}`: thin controllers, Dapper repositories in `Data/`, typed `Options`, only 6 `GeminiClientService` touchpoints, `ApiError` responses, `SupportAgent` protector stability, and `Services/Brd/` purity. |
| `.claude/rules/05-database.md` | Scoped database rules | Applies to `{database/**,backend/**/Data/**}`: idempotent `schema.sql` (`IF OBJECT_ID`/`IF COL_LENGTH`), zero seed data, `DENY SELECT` on secret columns in `mcp-reader.sql`, `MSSQLSERVER01`. |
| `.claude/skills/tars-api-endpoint/SKILL.md` | Skill: add/change API endpoint | Step-by-step recipe: `docs/sdd/API.md` → Controller/Service/Repo/DTO → `dotnet build` → Swagger & `tars-sql` verify → `api.service.ts`/`models.ts` → `npm run build`. |
| `.claude/skills/tars-feature/SKILL.md` | Skill: SDD full feature delivery | Explicit-invocation (`disable-model-invocation: true`) end-to-end checklist: write `docs/sdd/specs/<slug>.md`, get approval, update `API.md`/`PLAN.md`/`SPEC.md`, plan, build, verify, update `TASKS`/`DECISIONS`/`CHANGELOG`, run review agents. |
| `.claude/skills/tars-ticket-debug/SKILL.md` | Skill: ticket triage diagnostics | Structured checklist using `tars_ticket` MCP tool, state machine status check, `ModuleDocChunks`, Playwright `VerificationRuns`, and `logs/emails/`. |
| `.claude/skills/tars-ui-check/SKILL.md` | Skill: browser glitch audit | Checklist testing all routes × desktop `1366px`/mobile `375px` × light/dark themes, JS overflow checks, scrollbar audit, truncation, and interactive drawer/modal checks. |

---

### 6.3 Backend Solution, Host Configuration & Runtime State (`backend/` root, config, keys & static — 7 files)

| File | Role | Key Details & Relationships |
|---|---|---|
| `backend/Tars.sln` | Visual Studio solution | VS 17 solution linking `Tars.Api` and `Tars.Api.Tests` under `Any CPU` (`Debug\|Release`). |
| `backend/Tars.Api/Tars.Api.csproj` | Web API MSBuild project | Targets `net10.0`, `RootNamespace = Tars.Api`, `<UserSecretsId>ethan-api-7f3c2a91-5d4e-4b8a-9c61-2e0f8b6d4a17</UserSecretsId>`; excludes `logs/**`, `auth/**`, `keys/**`, `wwwroot/screenshots/**` from build/publish. References `Dapper 2.1.100`, `DocumentFormat.OpenXml 3.5.1`, `MailKit 5.0.0`, `Microsoft.Data.SqlClient 8.0.0`, `Microsoft.Playwright 1.65.1`, `PdfPig 0.1.16`, `Swashbuckle.AspNetCore 11.0.1`. |
| `backend/Tars.Api/appsettings.json` | Base runtime configuration | Configures `Logging`, `AllowedHosts`, `ConnectionStrings:DefaultConnection` (`localhost\MSSQLSERVER01;Database=SupportAgentDb`), `Gemini` (`ApiKey`, `MockGemini`, `EmbeddingModel`, `EmbeddingDimensions`, `TriageModel`, `FallbackModels`, `EmailClassifierModel`, `RetryDelaySeconds`, `RequestTimeoutSeconds`), `Mail` (`Enabled`, SMTP/IMAP, `ImapPollIntervalSeconds`), `App` (`ApiBaseUrl`, `FrontendBaseUrl`, `HmacSecret`, `MaskAuthHeadersInCurl`, `AllowedCorsOrigins`), and `Qdrant` (`Enabled: false`, `http://localhost:6333`, `CollectionName: tars_brd_chunks`). *(Security note: currently has a `Gemini:ApiKey` populated in config slot; move sensitive values to `dotnet user-secrets` before committing.)* |
| `backend/Tars.Api/Properties/launchSettings.json` | Visual Studio IDE debug profile | Defines profile `Tars.Api` with `ASPNETCORE_ENVIRONMENT=Development` and IIS/Kestrel dev URLs (overridden at startup by `Program.cs` `UseUrls(appOptions.Api)` → `http://localhost:5055`). |
| `backend/Tars.Api/Program.cs` | Composition root & HTTP pipeline | Loads `user-secrets`, env vars, CLI args in non-Dev too; binds 5 Options classes; configures CORS (origins + loopback/`.localhost`); configures Swagger `"TARS API"`; registers named `HttpClient("gemini")` (infinite timeout) & `HttpClient("qdrant")` (`BaseAddress`, `api-key` header, `TimeoutSeconds`); sets fixed-window rate limits (`knowledge` default 20/min, `doc-images` 120/min); sets Data Protection `SetApplicationName("SupportAgent")` + `./keys` + Windows DPAPI; registers 9 Data repos, 12 Services, `TicketJobQueue`, and 3 `HostedService`s (`QdrantStartupService`, `SupportTriageWorker`, `EmailPollingWorker`); creates `wwwroot/screenshots` & `auth`; maps `/` → `/swagger`. |
| `backend/Tars.Api/keys/key-fea338d1-8c16-434a-9dc6-eb228c7ed7fc.xml` | Runtime Data Protection key ring | Gitignored, hook-protected XML key persisted by ASP.NET Core DPAPI (`SupportAgent`) to decrypt `SupportTickets.ReporterAuthTokenEnc` across restarts. |
| `backend/Tars.Api/wwwroot/screenshots/.gitkeep` | Static directory placeholder | Preserves `wwwroot/screenshots/` in git while `.gitignore` excludes captured PNG/JPEG bug and Playwright step screenshots. |

---

### 6.4 Backend Controllers (`backend/Tars.Api/Controllers/` — 9 files)

| File | Role | Endpoints / Symbols & Responsibilities |
|---|---|---|
| `backend/Tars.Api/Controllers/ApiControllerBase.cs` | Shared API controller helpers | Record `ApiError(string Error)`, helpers `Fail`, `BadRequestError` (`400`), `NotFoundError` (`404`), `ConflictError` (`409`), and string trimmer `Clean`. |
| `backend/Tars.Api/Controllers/DashboardController.cs` | Admin shell metrics endpoint | `GET /api/dashboard/summary` → queries `TicketRepository.GetSummaryAsync()` and merges `GeminiClientService.IsMock` + `EmailService.Enabled`. |
| `backend/Tars.Api/Controllers/HrmsDocumentsController.cs` | Signed document & diagram delivery | `GET /api/hrms/documents/{token}` (rate limit `knowledge`, 15-min token, `410 Gone` if expired, inline PDF/DOCX/MD/TXT with `Cache-Control: private, no-store`); `GET /api/hrms/doc-images/{token}` (rate limit `doc-images`, 30-min token, `Cache-Control: private, max-age=900`). |
| `backend/Tars.Api/Controllers/HrmsIssuesController.cs` | Public HRMS ticket intake | `GET /api/hrms/modules?projectCode=` returns active modules/routes; `POST /api/hrms/issues` (`30 MB` cap) decodes PNG/JPEG screenshot (≤10 MB) to disk, normalizes route & matches module, caps console errors (50) & API calls (10), sanitizes `PageContext` & `UserJourney`, encrypts reporter token/storage via `ReporterTokenService`, optionally falls back email from storage snapshot & masks cURL auth headers, persists `New` ticket, enqueues `InitialTriage`, returns `202` + `Location`. |
| `backend/Tars.Api/Controllers/KnowledgeController.cs` | Help Assistant HTTP & SSE endpoints | `[EnableRateLimiting("knowledge")]` + `[RequestSizeLimit(65_536)]`: `POST /api/hrms/knowledge/ask` (JSON one-shot) and `POST /api/hrms/knowledge/ask/stream` (pre-validates before SSE headers, disables response buffering, streams `status`, `delta`, `step`, `reset`, `done`, `error`). |
| `backend/Tars.Api/Controllers/ModulesController.cs` | Modules, documents, BRD upload, Qdrant sync & reindex | `GetUploads` (`GET api/projects/{id}/brd-uploads`), `GetByProject` (merges `Documents` + `HasFile`), `Create`/`Update`/`Delete` modules (syncs Qdrant `moduleName` & invalidates `ProjectSearchMetaCache`), `RemoveDocument` (`DELETE api/modules/{id}/documents?fileName=`), `SyncAllToQdrant` (`POST api/modules/qdrant/sync`), `ReindexProjectDocuments` (`POST api/projects/{id}/reindex-documents`), `ReindexModuleDocuments` (`POST api/modules/{id}/reindex-documents`), `UploadBrd` (`POST api/modules/{id}/brd`, ≤30 MB, logs `Indexed`/`Failed` to `BrdUploads`), `GetChunks` (`GET api/modules/{id}/chunks`). |
| `backend/Tars.Api/Controllers/ProjectsController.cs` | Project Master CRUD & Qdrant project sync | `GET`, `GET /{projectId}`, `POST`, `PUT /{projectId}`, `DELETE /{projectId}` (cleans search cache & Qdrant), `POST /{projectId}/qdrant/sync`; `Decorate()` checks `EffectiveAuthStatePath` file existence while never exposing `TestPassword`. |
| `backend/Tars.Api/Controllers/TeamsController.cs` | Support teams & member routing CRUD | `GET`, `GET /{teamId}`, `POST`, `PUT /{teamId}`, `DELETE /{teamId}`, `POST /{teamId}/members` (`409` duplicate email), `DELETE /{teamId}/members/{memberId}`. |
| `backend/Tars.Api/Controllers/TicketsController.cs` | Ticket workflow, dev/user confirmation & reruns | `GetAll`, `GetByCode` (hydrates `TicketDetailDto`, JSON arrays, screenshot URLs, `DevVerifyUrl`), `DevConfirm` (`notBug` on open bug tracks or `fixed` on `WriteDestructive`), `ReporterConfirm` (`PendingUserConfirm` → `Closed`\|`Escalated`), `UserConfirm` (`GET /user-confirm` HMAC-verified HTML confirmation page), `Rerun` (`202` `JobTypes.Rerun`), `SimulateDevReply` (`Bug` tickets only). |

---

### 6.5 Backend Data Layer (`backend/Tars.Api/Data/` — 9 files)

| File | Role | Key Symbols & SQL Operations |
|---|---|---|
| `backend/Tars.Api/Data/DbConnectionFactory.cs` | Connection creation & async open helper | `IDbConnectionFactory.Create()` (`SqlConnection` using `ConnectionStrings:DefaultConnection`), `DbExtensions.OpenAsync()`. |
| `backend/Tars.Api/Data/BrdUploadRepository.cs` | Audit log for BRD/PRD uploads | `AddIndexedAsync`, `AddFailedAsync`, `ListAsync` (computes `IsCurrent` and `IsReplaced` via `OUTER APPLY` latest `Indexed` row per `(ModuleId, FileName)`). |
| `backend/Tars.Api/Data/DocumentFileRepository.cs` | Raw document binary store (`dbo.ModuleDocumentFiles`) | `SaveAsync` (transactional delete+insert + SHA-256), `GetAsync`, `ListAsync` (project-wide dictionary for `HasFile`), `ListProjectFilesAsync`, `ListModuleFilesAsync`, `ContentTypeFor`. |
| `backend/Tars.Api/Data/DocumentImageRepository.cs` | Extracted diagram/screenshot store (`dbo.ModuleDocImages`) | Types `ExtractedDocImage`, `DocImageMeta`, `DocImageBinary`; methods `ReplaceAsync`, `DeleteByDocumentAsync`, `GetMetadataByIdsAsync` (500-ID batches), `GetMetadataBySectionFamilyAsync`, `GetBinaryAsync`, `ParseIds`. |
| `backend/Tars.Api/Data/KnowledgeRepository.cs` | Help Assistant audit logging (`dbo.KnowledgeQueries`) | `LogAsync(...)` — truncates inputs (`moduleName` 200, `routePath` 500, `question` 1000, `reporterEmail` 255), logs `Reason`, `Intent`, `TopScore`, `Mode`, returns `QueryId`. |
| `backend/Tars.Api/Data/ModuleRepository.cs` | Modules, chunks, Qdrant hydration & route matcher | CRUD (`DeleteAsync` unlinks `SupportTickets.ModuleId`), `ReplaceDocumentAsync` (acquires `UPDLOCK, HOLDLOCK` on `ProjectModules`, deletes old document chunks, runs image callback + inserts chunks + recomputes module stats), `RemoveDocumentAsync` (deletes chunks, `ModuleDocImages`, `ModuleDocumentFiles`, refreshes stats), `GetChunksByIdsAsync`, `GetSectionFamilyChunksAsync`, `GetProjectMetadataForSearchAsync`, `GetModuleVocabularyRowsAsync`, `GetAllChunksForBackfillAsync`, plus static/instance `Match` / `NormalizePath` / `RouteMatches` (`*`, `**`, `:param` + prefix child match). |
| `backend/Tars.Api/Data/ProjectRepository.cs` | Projects CRUD & secure projection | `ListSql` omits `TestPassword` and projects `HasPassword`; `UpdateAsync` preserves stored password if blank unless `ClearPassword = true`; `DeleteAsync` deletes `SupportTickets` then `Projects` in transaction. |
| `backend/Tars.Api/Data/TeamRepository.cs` | Teams & members CRUD | Hydrates `Team.Members`; `DeleteAsync` sets `Projects.TeamId = NULL` before deleting team; duplicate-email lookup helper. |
| `backend/Tars.Api/Data/TicketRepository.cs` | Tickets & verification runs persistence | `CreateAsync` generates `SUP-{1000+TicketId}`; `GetSummariesAsync` (`TOP 500`); `FindByMessageIdsAsync`; `UpdateAsync` automatically purges reporter token fields when `Status` is in `TicketStatus.Terminal`; `PurgeExpiredReporterTokensAsync` clears expired or `>24h` null-expiry tokens; `AddRunAsync`, `GetRunsAsync`, `GetSummaryAsync`. |

---

### 6.6 Backend Models & Options (`backend/Tars.Api/Models/` — 3 files)

| File | Role | Key Types & Constants |
|---|---|---|
| `backend/Tars.Api/Models/Options.cs` | Strongly-typed `IOptions<T>` configs | `GeminiOptions` (`UseMock`, OCR limits, model fallback settings), `MailOptions`, `KnowledgeOptions` (`TopK=8`, `FollowUpPenalty=0.05`, `TitleMatchWeight=0.08`, `MinScore=0.55`, `MinScoreMock=0.12`, `CurrentModuleBoost=0.05`, `ConversationTopicBoost=0.08`, `AnchoredDocumentBoost=0.03`, `AnswerTimeoutSeconds=25`, `RateLimitPerMinute=20`, messages), `AppOptions`, `QdrantOptions` (`Enabled`, `BaseUrl`, `ApiKey`, `CollectionName="tars_brd_chunks"`, `TimeoutSeconds`). |
| `backend/Tars.Api/Models/Entities.cs` | SQL entities & workflow constants | `Team`, `TeamMember`, `Project` (`EffectiveAuthStatePath`), `ProjectModule` (`Documents`), `ModuleDocChunk` (`DocumentName`, `ImageIdsJson`), `SupportTicket` (`[JsonIgnore] ReporterAuthTokenEnc`, runtime `TargetRoute`/`ModulesOverview`), `VerificationRun` (`StepsJson`, `[JsonIgnore] Inconclusive`), `TicketStatus` (16 statuses + `Terminal`), `TriageTypes`. |
| `backend/Tars.Api/Models/Dtos.cs` | API/DTO contracts & sanitizers | `JsonDefaults.Web`; Team/Project/Module/Document/Upload DTOs (`BrdUploadResultDto`, `ReindexDocumentsResultDto`, `QdrantSyncResultDto`); `HrmsIssueDto`, `JourneyEventDto` (`Sanitize()` max 60 + JWT regex mask), `PageContextDto` (`Sanitized()`), `StorageSnapshotDto`; Ticket & Confirm DTOs (`RunStepDto`, `TicketDetailDto`, `DevConfirmDto`, `ReporterConfirmDto`); `TriageResult`, `ReporterSession`, `TicketJob`, `JobTypes`; Knowledge DTOs (`KnowledgeTurnDto`, `KnowledgeAskDto`, `KnowledgeImageDto`, `KnowledgeAnswerDto`, `KnowledgeAttachmentDto`, `KnowledgeCandidateDto`, `KnowledgeStreamEvent`, `KnowledgeIntents`, `ProjectChunk`, `ProjectSearchMetaRow`, `ModuleVocabRow`, `BackfillChunkRow`). |

---

### 6.7 Backend Core Services (`backend/Tars.Api/Services/` — 19 files)

| File | Role | Key Mechanics & Interactions |
|---|---|---|
| `backend/Tars.Api/Services/DocumentLinkService.cs` | Signed URL token minter/verifier | Domain-separated SHA-256 keys from `App:HmacSecret`: document download tokens (`"tars.document-link.v1\|"`, 15 min, `CreateUrl`/`Verify`) and extracted image tokens (`"tars.doc-image.v1\|"`, 30 min, `CreateImageUrl`/`VerifyImageToken`). |
| `backend/Tars.Api/Services/DocumentMatcher.cs` | Explicit document request resolver | Regex `LooksLikeDocumentRequest`, `RequestedType` (`brd\|prd\|sop`), `TopicTerms` (5-char prefix stems), `Match(message, docs, context, anchoredModuleId?, anchoredDocuments?)` scoring exact/anchored/ambiguity ties. |
| `backend/Tars.Api/Services/EmailService.cs` | SMTP notifications, IMAP polling & disk log | Builds HTML notification mails with cURL, BRD rule, CID inline screenshots, and confirmation buttons; `SendAsync` via MailKit SMTP (or saves to `logs/emails/{ts}_{CODE}.html` when disabled/unconfigured); `PollUnreadAsync` reads unseen IMAP Inbox messages, skips auto-replies, strips HTML/quoted text (`StripQuoted`). |
| `backend/Tars.Api/Services/GeminiClientService.cs` | Gemini REST client & 6 AI touchpoints | Manages HTTP calls to Gemini (`EmbedDocumentsAsync`, `EmbedQueryAsync`/`EmbedQueriesAsync`, `TriageAsync`, `ClassifyReplyAsync`, `OcrPdfPagesAsync`, `AnswerFromDocumentsAsync` + `StreamJsonAsync`); tracks daily-quota exhaustion (`ExhaustedUntil`, 15 min park); implements deterministic `MockEmbed` (256-d FNV-1a stem vector), `Cosine`, `MockTriage`, `MockClassify`, and `Normalize`/`GuardErrorAssertion` safety rules. |
| `backend/Tars.Api/Services/GuideJsonPeek.cs` | Incremental SSE JSON scanner | `Read(string partial)` extracts partial `intent`, `inScope`, streaming `answer` text (skipping broken trailing escapes), and closed `steps[]` items cleanly during Gemini SSE streaming. |
| `backend/Tars.Api/Services/HmacTokenService.cs` | Confirmation link HMAC signer/verifier | Signs `"{CODE}\|{outcome}"` using HMAC-SHA256 (`CryptographicOperations.FixedTimeEquals`), builds `UserConfirmLink`, `DevVerifyLink`, and `TrackingLink`. |
| `backend/Tars.Api/Services/IntentRules.cs` | Deterministic action-intent guard | Regexes `LooksLikeActionRequest` (excluding document requests) and `LooksLikeActionStatus` so the assistant never pretends it performed HRMS writes. |
| `backend/Tars.Api/Services/JourneyAnalyzer.cs` | Static journey & write-failure analyzer | `WriteControlRx`, `FindFailedWrite` (pairs write click followed ≤20s by failing non-GET call or write-named endpoint), `ReplaySteps` (skips error dialogs, stops before write controls, pairs CSS + `tag:has-text`), `MergeWithReplay`, `Describe`. |
| `backend/Tars.Api/Services/KnowledgeService.cs` | Help Assistant RAG & orchestration | Queries Qdrant in parallel (project-wide + `activeModuleId` across `gemini` and `mock-only` points) with SQL lexical fallback (`RetrieveViaSqlAsync`); uses `ProjectSearchMetaCache` for spelling + `TitleBonusFor` IDF; resolves multi-turn `ConversationAnchor` (ignoring `OutOfScope` turns & `IsTrivialFiller`); enforces `MinScore` gate on `Gated`; expands SOP sequences (`WithSectionFamilyAsync`); collects & attaches extracted figures (`CollectCandidateImagesAsync` + `BuildAnswerImages` w/ diagram/step deterministic fallback); orchestrates SSE streaming & logs to `KnowledgeRepository`. |
| `backend/Tars.Api/Services/ModuleNameMatcher.cs` | Fuzzy module name resolver from prose | `NamedIn(text, modules)` filters generic HRMS nouns and shared module tokens, matches plural-trimmed or distance-≤1 (≥5 chars) distinctive words, returns `null` on ties. |
| `backend/Tars.Api/Services/PlaywrightRunnerService.cs` | Read-only Playwright QA reproduction | Manages lazy Chromium (`_gate`), isolated contexts per run, injects `ReporterSession` (`AddInitScriptAsync` + `RouteAsync` auth headers on `AllowedHosts`) or falls back to `EnsureLoggedInAsync` (`auth/{CODE}-auth.json`), attaches listeners post-login (console errors, non-aborted request failures, non-2xx, 200 empty lists when `ReportsMissingData`), executes read-only steps (`WriteControlRx` blocked), runs `CheckDropdownAsync`, captures step & full-page screenshots, and marks broken selectors `Inconclusive`. |
| `backend/Tars.Api/Services/ProjectSearchMetaCache.cs` | Thread-safe in-memory search metadata cache | Caches `QuerySpelling` vocabularies, document lists, `ModuleTitleTerms`, and `TitleBonusFor` IDF maps per project & module with optimistic version counters—no vector blobs stored in memory. Invalidated on module/doc/project changes. |
| `backend/Tars.Api/Services/QdrantSyncService.cs` | Batch Qdrant backfill & project re-sync | Streams SQL chunks via `GetAllChunksForBackfillAsync(100)` (`EnsureAndBackfillIfEmptyAsync`, `SyncAllAsync`, `SyncProjectAsync`), embeds missing batches via `GeminiClientService`, computes `MockEmbed`, and upserts points + `ImageIds`. |
| `backend/Tars.Api/Services/QdrantVectorService.cs` | Raw Qdrant HTTP REST client | Manages `tars_brd_chunks` collection (`gemini` + `mock` Cosine named vectors) and 4 payload indexes (`projectId`, `moduleId`, `documentName`, `sectionFamily`); implements `UpsertPointsAsync`, `QueryAsync`, `DeleteByDocumentAsync`/`Module`/`Project`, `UpdateModuleNameAsync`, `CountAsync`, `GetDocumentGeminiVectorsAsync` (scroll). |
| `backend/Tars.Api/Services/QuerySpelling.cs` | Domain-scoped typo corrector | Builds per-project/module vocabulary (`≥3` chars) and corrects query words (`≥5` chars) within Optimal-String-Alignment distance (`≤1` for len ≤8, `≤2` above) preserving case. |
| `backend/Tars.Api/Services/RagDocumentService.cs` | BRD indexing & triage Top-K retrieval | `IndexAsync` runs `BrdDocumentReader` → `BrdChunker` → reuses unchanged Qdrant Gemini vectors → embeds fresh chunks → saves `ModuleDocImages` + `ModuleDocChunks` in locked transaction → saves `ModuleDocumentFiles` → invalidates cache → syncs Qdrant. `RetrieveAsync` performs spell-corrected Qdrant (or SQL fallback) retrieval returning Top-5 `[Document · Section · p. X–Y]` citations. |
| `backend/Tars.Api/Services/ReporterTokenService.cs` | Reporter JWT/storage protection & parsing | Encrypts/decrypts `{T, Ls, Ss}` bundle with `IDataProtector("SupportAgent.ReporterToken.v1")`, locates JWT from explicit field/captured cURLs/storage keys, checks `exp`, learns auth header format (`DetectAuthHeader`), extracts fallback reporter email (`FindEmailInSnapshot`), masks tokens in cURLs (`MaskCurl`). |
| `backend/Tars.Api/Services/SupportToolSignals.cs` | TARS widget failure & vague-report detector | Tracks `StartedAtUtc` (10-min `RecentRestart`), `NamesSupportWindow`, `SoundsStuck`, `IsVague`. |
| `backend/Tars.Api/Services/TicketWorkflowService.cs` | Core ticket state machine orchestrator | Implements `InitialTriageAsync`, `HandleSupportToolAsync`, `HandleReadBugAsync`, `HandleWriteBugAsync` (including read-only `preWrite` Playwright check before token purge), `HandleDevReplyAsync`, `RetestAsync`, `DevConfirmAsync`, `DevNotABugAsync`, `UserConfirmAsync`, `IsTeamSenderAsync`. |

---

### 6.8 Backend BRD Parsing, OCR, Image Extraction & Chunking Engine (`backend/Tars.Api/Services/Brd/` — 12 files)

| File | Role | Key Components & Logic |
|---|---|---|
| `backend/Tars.Api/Services/Brd/BrdModel.cs` | Shared BRD domain records & image helpers | Records `BrdImage`, `BrdBlock`, `BrdChunk`, `BrdReadResult`, `BrdReadException`; internal `BrdImageHelpers` (PDF min `140×100` px, min `4096` B, watermark threshold `≥3` pages, PNG IHDR / JPEG SOF header dimension reader, caption regex `CaptionPattern`). |
| `backend/Tars.Api/Services/Brd/BrdFileType.cs` | Extension & magic-byte validator | Validates `.pdf` (`%PDF-`), `.docx` (`PK\x03\x04`), `.md`/`.txt` (UTF-16 BOM or NUL-free UTF-8). |
| `backend/Tars.Api/Services/Brd/BrdDocumentReader.cs` | Ingestion & OCR orchestrator | Routes upload to PDF/DOCX/plain-text readers; enforces `MaxOcrPagesPerUpload` (40); batches OCR mini-PDFs (`OcrPagesPerRequest=4`, splits halves if `>15 MB`, retries page-by-page); runs `SectionPath` + `BuildBlocks` pairing extracted images with blocks/captions. |
| `backend/Tars.Api/Services/Brd/BrdChunker.cs` | Section-scoped sliding-window chunker | Merges same-section `BrdBlock`s (`DefaultTargetChars=800`, `DefaultOverlapChars=120`), uses `TextBoundaries`, assigns `StartPage`/`EndPage`, links `ImageIndexes` by offset overlap/page span, and appends `[Visual: caption]`. |
| `backend/Tars.Api/Services/Brd/DocxBrdReader.cs` | OpenXML Word `.docx` parser | Extracts heading hierarchy (`heading`/`title` styles + outline levels), honest page breaks (`PageBreakBefore`, `BreakValues.Page`, `LastRenderedPageBreak`), non-duplicated textbox text (`OwnRuns`), tables (`Table: h1 \| h2` & `h1: v1 · ...`), embedded PNG/JPEG `A.Blip` images, filters repeated `≥3`-page logos, pairs captions. |
| `backend/Tars.Api/Services/Brd/PdfBrdReader.cs` | PdfPig layout, table, heading & image extractor | Groups words by baseline tolerance (`SameLine`), splits multi-column lines, strips `RepeatedEdgeLines` headers/footers, merges wrapped table cells (`MergeWrappedTableRows`), detects headings (font scale `≥1.15`, bold, no lowercase starts, ignores tables), extracts & deduplicates PDF XObject PNG/JPEG images (`ExtractDocumentImages`/`FilterDocumentImages`), builds OCR mini-PDFs (`ExtractPages`). |
| `backend/Tars.Api/Services/Brd/PlainTextBrdReader.cs` | Strict Markdown & plain-text reader | Decodes strict UTF-8 / UTF-16 BOM, splits `\f` pages, strips MD table separators & inline formatting, detects headings. |
| `backend/Tars.Api/Services/Brd/HeadingDetector.cs` | Plain-text heading & furniture classifier | Recognizes Markdown `#`, multi-level numbering, `Section`/`Chapter`/`Annexure`, ALL-CAPS (`≤8` words, never table rows or sentences), and `IsPageFurniture`. |
| `backend/Tars.Api/Services/Brd/SectionPath.cs` | Hierarchical section breadcrumb tracker | Tracks numbered/top-level parent headings and produces `"TopLevel › Child"` section titles. |
| `backend/Tars.Api/Services/Brd/TextBoundaries.cs` | Grapheme- & sentence-safe splitter | `FindBreak` priority: `\n\n` > sentence enders (incl. Indic `।॥`, CJK `。`, Arabic `؟۔`) > `\n` > whitespace > UAX #29 grapheme cluster; `NextChunkStart`. |
| `backend/Tars.Api/Services/Brd/TextNormalizer.cs` | Canonical Unicode NFC cleaner | Normalizes text to `FormC` preserving ZWNJ/ZWJ, cleans newlines & whitespace. |
| `backend/Tars.Api/Services/Brd/TextQualityAnalyzer.cs` | PDF text-layer reliability scorer | Flags `Blank`, `ImageOnly`, and `Garbled` pages (`>2%` `U+FFFD`/PUA/control, legacy non-Unicode Indic fonts `Bijoy`/`Kruti`/`DevLys`/`Chanakya`/`Walkman`/`Shusha`/`*MJ`, or detached Indic vowel marks). |

---

### 6.9 Backend Background Workers (`backend/Tars.Api/Workers/` — 4 files)

| File | Role | Execution & Lifecycle Behavior |
|---|---|---|
| `backend/Tars.Api/Workers/TicketJobQueue.cs` | Bounded async FIFO job queue | `Channel<TicketJob>` (capacity `500`, `SingleReader=true`, `BoundedChannelFullMode.Wait`). |
| `backend/Tars.Api/Workers/SupportTriageWorker.cs` | Sequential ticket triage & Playwright runner | Recovers `New`, `Analyzing`, `RetestQueued` rows at startup (note: does not recover `Reproducing`/`Retesting`); purges expired reporter tokens on job dequeue; invokes `InitialTriageAsync`/`RetestAsync`; sets `TicketStatus.Error` on unhandled failure. |
| `backend/Tars.Api/Workers/EmailPollingWorker.cs` | IMAP developer reply listener | Exits cleanly if `!Mail:Enabled` or credentials blank; polls `PollUnreadAsync` every `ImapPollIntervalSeconds` (min 5s), correlates `[SUP-\d+]` or `In-Reply-To`/`References`, enforces `IsTeamSenderAsync`, triggers `HandleDevReplyAsync`. |
| `backend/Tars.Api/Workers/QdrantStartupService.cs` | Startup Qdrant collection init & backfill | On host boot, skips if `!Qdrant:Enabled`, else calls `QdrantSyncService.EnsureAndBackfillIfEmptyAsync` and catches connectivity errors so API falls back safely to SQL search. |

---

### 6.10 Backend xUnit Test Suite (`backend/Tars.Api.Tests/` — 10 files)

Deterministic unit tests verifying parsing, matching, security signatures, streaming JSON recovery, conversation anchoring, and stubbed HTTP Qdrant contracts (run with `dotnet test backend\Tars.Api.Tests --artifacts-path <temp dir>`).

| File | Coverage Area |
|---|---|
| `backend/Tars.Api.Tests/Tars.Api.Tests.csproj` | Test project (`net10.0`, `xunit 2.9.3`, `xunit.runner.visualstudio 3.1.4`, `Microsoft.NET.Test.Sdk 17.14.1`, refs `Tars.Api`). |
| `backend/Tars.Api.Tests/DocumentImageExtractionTests.cs` | Synthetic PNG/JPEG/PDF/DOCX extraction, small-icon & repeated-watermark filtering, `BrdChunker` visual markers, `GeminiClientService.ParseGuideAnswer` image indices, `BuildAnswerImages` fallback & module boundary guard. |
| `backend/Tars.Api.Tests/DocumentLinkTests.cs` | `DocumentLinkService` document & image signed URL creation, expiry (`410` semantics), signature tampering, cross-token domain isolation, wrong-secret checks. |
| `backend/Tars.Api.Tests/DocumentRequestTests.cs` | `DocumentMatcher.LooksLikeDocumentRequest`, `RequestedType`, and single vs tied `Match` outcomes. |
| `backend/Tars.Api.Tests/GuideJsonPeekTests.cs` | Character-by-character incremental JSON extraction of `intent`, `inScope`, partial `answer`, escapes, `steps[]`, and Markdown fences. |
| `backend/Tars.Api.Tests/IntentRulesTests.cs` | `IntentRules.LooksLikeActionRequest` & `LooksLikeActionStatus` positive/negative classification cases. |
| `backend/Tars.Api.Tests/ModuleNameMatcherTests.cs` | Deterministic module identification, generic-word filtering, 1-typo tolerance, and tie rejection. |
| `backend/Tars.Api.Tests/MultiTurnConversationTests.cs` | Multi-turn `ConversationAnchor` across 4+ turns, filler/out-of-scope filtering, strict score gate, topic switch, contextual SOP requests, stubbed Qdrant parallel module querying, `WithSectionFamilyAsync`. |
| `backend/Tars.Api.Tests/PdfReaderTests.cs` | `PdfBrdReader` wrapped table row merging, bold-lede/column false-positive heading guards, and `SectionPath`. |
| `backend/Tars.Api.Tests/QdrantVectorServiceTests.cs` | Stubbed `HttpMessageHandler` tests for `QdrantVectorService` collection/index creation, 100-point upsert batching, filtered vector query, delete/payload updates, `CountAsync`, `GetDocumentGeminiVectorsAsync` pagination, and `TitleBonusFor` IDF math. |

---

### 6.11 Database Scripts & Tools (`database/` & `tools/mcp/tars-sql/` — 6 files)

| File | Role | Key Details |
|---|---|---|
| `database/schema.sql` | Pure idempotent SQL Server DDL | Creates `SupportAgentDb` + all **11 tables**, missing upgrade columns (including dropping legacy `EmbeddingJson`), reconciles `ChunkCount`/`DocumentName`/`BrdUploads`, migrates legacy ticket statuses, and creates 11 indexes. Contains zero seed data. |
| `database/mcp-reader.sql` | Read-only MCP database account setup | Creates `tars_mcp_reader` (`WITHOUT LOGIN`), grants `db_datareader`, and executes `DENY SELECT` on `Projects(TestPassword)` and `SupportTickets(ReporterAuthTokenEnc)`. |
| `tools/mcp/tars-sql/package.json` | Node MCP server manifest | `"tars-sql-mcp"`, Node `>=18`, deps `@modelcontextprotocol/sdk 1.32.2`, `zod 4.6.7`. |
| `tools/mcp/tars-sql/package-lock.json` | npm lockfile for `tars-sql-mcp` | Pins exact MCP SDK + Hono/Zod dependency graph (1,231 lines). |
| `tools/mcp/tars-sql/Invoke-TarsSql.ps1` | Sandboxed PowerShell SQL query runner | Connects via `lpc:localhost\MSSQLSERVER01` shared memory, Windows Auth, `Pooling=false`, switches session to `EXECUTE AS USER = N'tars_mcp_reader' WITH NO REVERT`, runs parameterized queries (max 1–1000 rows), returns JSON stdout. |
| `tools/mcp/tars-sql/server.mjs` | Read-only SQL MCP stdio server | Exposes **6 tools**: `tars_sql_info`, `tars_sql_list_tables`, `tars_sql_describe_table`, `tars_sql_query`, `tars_ticket`, `tars_ticket_stats`; scrubs credentials/JWTs via `maskSecrets`. |

---

### 6.12 Drop-In HRMS Angular Integration Kit (`hrms-integration-kit/` — 3 files)

| File | Role | Key Symbols & Integration Behavior |
|---|---|---|
| `hrms-integration-kit/INTEGRATION.md` | Host HRMS adoption manual | Explains copying the 2 `.ts` files, registering `SupportCaptureInterceptor` (excluding TARS URL from HRMS JWT interceptors), configuring `<app-support-header-widget>` inputs (`routeProvider`, `contextProvider`, `tokenProvider`, `showAsk`, `defaultTab`, Sushi `--sa-*` variables), CORS, SSE streaming, and smoke verification. |
| `hrms-integration-kit/support-capture.interceptor.ts` | Client telemetry buffer & HTTP interceptor | Exports `SUPPORT_AGENT_API_URL` (`'http://localhost:5055'`), `SKIP_SUPPORT_CAPTURE`, `JOURNEY_STORAGE_KEY` (`'__tarsJourney'`), `SupportBufferService` (records ≤10 HTTP cURL calls, ≤20 console/window errors, ≤50 `JourneyEvent` steps persisted in `sessionStorage`, masks typed values as `[typed N chars]` & skips TARS modal events via `OWN_WINDOW`), functional `supportCaptureInterceptor` & class `SupportCaptureInterceptor`. |
| `hrms-integration-kit/support-header-widget.component.ts` | Standalone `<app-support-header-widget>` modal | Renders header **Help** trigger + two-tab dialog: **How can I help?** (native `fetch` SSE consumer against `/ask/stream` with auto-retry and permanent fallback to `/ask` on `404`, live streamed steps, extracted BRD image gallery + zoom modal, signed document download cards, candidate buttons, "Still stuck?" escalation) and **Report a bug** (module dropdown `/api/hrms/modules`, `Ctrl+V` screenshot paste, consent checkbox sharing `readToken` + `snapshotStorage()`, 60s timeout submit to `/api/hrms/issues`). |

---

### 6.13 Frontend Workspace, Config, Styles & Root Shell (`frontend/tars-ui/` root, `.vscode/`, `public/`, `src/` — 22 files)

| File | Role | Key Details |
|---|---|---|
| `frontend/tars-ui/.editorconfig` | Editor formatting baseline | 2-space indent, UTF-8, single quotes for `.ts`. |
| `frontend/tars-ui/.gitignore` | Angular-specific ignores | Excludes `dist/`, `.angular/cache`, `node_modules/`, preserves `.vscode/{settings,tasks,launch,extensions,mcp}.json`. |
| `frontend/tars-ui/.prettierrc` | Prettier config | `printWidth: 100`, `singleQuote: true`, `angular` HTML parser. |
| `frontend/tars-ui/README.md` | Frontend dev commands | `npm install`, `npm start` (`:4200`), `npm run build` (`dist/tars-ui`), architecture file pointers. |
| `frontend/tars-ui/package.json` | npm package manifest | `@angular/* ^22.3.0`, `rxjs ~7.8.0`, `typescript ~6.0.2`, `prettier ^3.8.1`, `npm@11.16.0`. |
| `frontend/tars-ui/package-lock.json` | Frontend npm lockfile | Pinned transitive dependency graph (6,686 lines). |
| `frontend/tars-ui/angular.json` | Angular CLI build/serve config | Builder `@angular/build:application`, SCSS inline styles, `public/` assets, `src/styles.scss`, production budgets (`500kB`/`1MB` initial, `4kB`/`8kB` component style). |
| `frontend/tars-ui/tsconfig.json` | Base TypeScript config | Strict flags (`noImplicitOverride`, `noPropertyAccessFromIndexSignature`, `strictInjectionParameters`, `strictInputAccessModifiers`), `ES2022`. |
| `frontend/tars-ui/tsconfig.app.json` | App compilation config | Includes `src/**/*.ts`, excludes `**/*.spec.ts`. |
| `frontend/tars-ui/tsconfig.spec.json` | Unit test TypeScript config | Configures `vitest/globals` types for `src/**/*.spec.ts`. |
| `frontend/tars-ui/.vscode/extensions.json` | Recommended IDE extensions | Suggests `angular.ng-template`. |
| `frontend/tars-ui/.vscode/launch.json` | Chrome attach debug config | Configures `ng serve` (`:4200`) & `ng test` Chrome launch profiles. |
| `frontend/tars-ui/.vscode/tasks.json` | Background npm watch tasks | Defines background problem matchers for `npm: start` and `npm: test`. |
| `frontend/tars-ui/public/tars-logo.svg` | Vector brand icon | Sushi-red speech bubble with white `"T"` + AI spark (matches `docs/brand/tars-logo.svg`). |
| `frontend/tars-ui/public/tars-logo-48.png` | Raster brand icon | 48×48 PNG version of TARS logo. |
| `frontend/tars-ui/public/favicon.ico` | Browser favicon | Multi-resolution icon for browser tab. |
| `frontend/tars-ui/src/index.html` | SPA HTML shell | Sets title `"TARS · AI Support, BRD Triage & QA"`, executes pre-boot theme detection (`tars.theme` / `ethan.theme`), loads DM Sans + JetBrains Mono fonts. |
| `frontend/tars-ui/src/main.ts` | Application bootstrap | Calls `bootstrapApplication(App, appConfig)`. |
| `frontend/tars-ui/src/styles.scss` | Global Sushi Design System | Defines `--sushi-*` palette ramps, light/dark semantic tokens, custom slim scrollbars, layout classes (`.content` scroll container), buttons, forms, badges/pills, tables (`td.fill`, `.cell-url`), drawers, modals, dark `.terminal`, callouts, `.kv`, `.tabs`, `.stat-grid`, toasts, thumbs. |
| `frontend/tars-ui/src/app/app.config.ts` | Angular root providers | `provideBrowserGlobalErrorListeners()`, `provideHttpClient(withFetch(), withInterceptors([httpErrorInterceptor]))`, `provideRouter(routes, withComponentInputBinding(), withInMemoryScrolling({ scrollPositionRestoration: 'top' }))`. |
| `frontend/tars-ui/src/app/app.routes.ts` | Client router table | Standalone `/dev-verify/:ticketCode`; shell (`ShellComponent`) routes `/projects` (default redirect), `/teams`, `/modules`, `/tickets`, `/tickets/:ticketCode`, `/integration`. |
| `frontend/tars-ui/src/app/app.ts` | Root component | Initializes `ThemeService` and mounts `<router-outlet />`, `<app-toast-stack />`, `<app-confirm-dialog />`. |

---

### 6.14 Frontend Core Services, Interceptors & Utilities (`frontend/tars-ui/src/app/core/` — 11 files)

| File | Role | Key Exports |
|---|---|---|
| `frontend/tars-ui/src/app/core/config.ts` | Runtime API URL resolver | `API_BASE_URL` reading `window.TARS_API_URL \|\| window.ETHAN_API_URL \|\| window.SUPPORT_AGENT_API_URL \|\| 'http://localhost:5055'`. |
| `frontend/tars-ui/src/app/core/models.ts` | TypeScript domain & API interfaces | Mirrors backend DTOs (`Team`, `Project`, `ProjectModule`, `ModuleDocument`, `Chunk`, `BrdUploadResult`, `BrdUpload`, `TicketSummary`, `SupportTicket`, `TicketDetail`, `VerificationRun`, `RunStep`, `DevConfirm`, `ReporterConfirm`, `SimulateReplyResult`, `HrmsIssue`, `DashboardSummary`). |
| `frontend/tars-ui/src/app/core/api.service.ts` | Typed REST client | `ApiService` (`firstValueFrom` wrappers for summary, teams/members, projects, modules/BRD/chunks/uploads, tickets/devConfirm/reporterConfirm/rerun/simulateReply, `submitIssue`, plus endpoint string getters). |
| `frontend/tars-ui/src/app/core/http-error.interceptor.ts` | HTTP error normalizer | `ApiError`, `httpErrorInterceptor`, `toApiError`, `errorMessage()`. |
| `frontend/tars-ui/src/app/core/ticket-meta.ts` | Status/triage badges & date utils | `STATUS`, `TRIAGE`, `statusMeta`, `triageMeta`, `TERMINAL_STATUSES`, `IN_FLIGHT_STATUSES`, `isOpen`, `toDate`, `timeAgo`, `fullDate`, `initials`. |
| `frontend/tars-ui/src/app/core/route-match.ts` | Client route-pattern tester | `normalizePath`, `routeMatches` mirroring `ModuleRepository` regex logic for live UI testing. |
| `frontend/tars-ui/src/app/core/setup-status.service.ts` | Onboarding & shell status state | `summary`, `offline` signals, computed `steps`, `completed`, `setupDone`, `refresh()`. |
| `frontend/tars-ui/src/app/core/page.service.ts` | Top-bar metadata & CTA controller | `PageService` (`header` signal, `set`, `setAction`) and `usePage()` destroy-safe helper. |
| `frontend/tars-ui/src/app/core/confirm.service.ts` | Confirmation modal state | `ConfirmService` (`pending`, `ask`, `answer`) driving `ConfirmDialogComponent`. |
| `frontend/tars-ui/src/app/core/toast.service.ts` | Global notification queue | `ToastService` (≤5 toasts, auto-dismiss 4.2s / 6.5s). |
| `frontend/tars-ui/src/app/core/theme.service.ts` | Light/dark theme controller | `ThemeService` (`localStorage['tars.theme']` with `ethan.theme` migration, `html[data-theme]`, `<meta name="theme-color">`). |

---

### 6.15 Frontend Shared Components & Layout Shell (`frontend/tars-ui/src/app/shared/` — 14 files)

| File | Role | Key Exports |
|---|---|---|
| `frontend/tars-ui/src/app/shared/curl-viewer.component.ts` | Terminal cURL block + response preview | `CurlViewerComponent` (copy-to-clipboard, HTTP badge, toggle response preview). |
| `frontend/tars-ui/src/app/shared/drawer.component.ts` | Slide-over right drawer | `DrawerComponent` (`Escape` close, width input, footer slot). |
| `frontend/tars-ui/src/app/shared/modal.component.ts` | Centered modal & confirmation dialog | `ModalComponent`, `ConfirmDialogComponent`. |
| `frontend/tars-ui/src/app/shared/lightbox.component.ts` | Fullscreen screenshot viewer | `LightboxComponent` (zoom modal, "Open in new tab", `Escape`). |
| `frontend/tars-ui/src/app/shared/empty-state.component.ts` | Standardized empty screen card | `EmptyStateComponent` (icon, title, message, CTA projection). |
| `frontend/tars-ui/src/app/shared/skeleton.component.ts` | Shimmer placeholder rows | `SkeletonComponent` during async fetches. |
| `frontend/tars-ui/src/app/shared/status-badge.component.ts` | Unified pill badges | `StatusBadgeComponent` (pulsing dot on live statuses), `HttpBadgeComponent`. |
| `frontend/tars-ui/src/app/shared/toast-stack.component.ts` | Floating toast host | `ToastStackComponent`. |
| `frontend/tars-ui/src/app/shared/time-ago.pipe.ts` | UTC date display pipes | `TimeAgoPipe`, `FullDatePipe`. |
| `frontend/tars-ui/src/app/shared/icon.component.ts` | Self-contained SVG icon set | `IconName`, `IconComponent` (inline vector paths, zero icon fonts). |
| `frontend/tars-ui/src/app/shared/layout/layout.service.ts` | Responsive nav state | `LayoutService` (`navOpen`, `toggleNav`, `closeNav`). |
| `frontend/tars-ui/src/app/shared/layout/shell.component.ts` | Main workspace frame | Wraps sidebar + topbar + scrollable `.content`, resets scroll on route change, polls `SetupStatusService.refresh()` every 15s. |
| `frontend/tars-ui/src/app/shared/layout/sidebar.component.ts` | Navigation & live status rail | Groups `Setup` (`Projects`, `Teams`, `Modules & BRDs`), `Operations` (`Tickets`), `Connect` (`HRMS API & Kit`), progress checklist, live `Gemini` & `Mail` status pills. |
| `frontend/tars-ui/src/app/shared/layout/topbar.component.ts` | Sticky glass header bar | Breadcrumbs, live project/module/open-ticket summary pill, theme toggle, page CTA button. |

---

### 6.16 Frontend Feature Components (`frontend/tars-ui/src/app/features/` — 10 files)

| File | Role | Key Capabilities & Interactions |
|---|---|---|
| `frontend/tars-ui/src/app/features/dev-verify/dev-verify-page.component.ts` | Standalone `/dev-verify/:ticketCode` page | Outside shell; renders ticket description, violated rule, cURL, screenshot; submits `POST /dev-confirm` (`fixed` for `WriteDestructive` or `notBug` for any open bug). |
| `frontend/tars-ui/src/app/features/hrms-api/integration-page.component.ts` | `/integration` docs & test sender | Interactive API guide (`/issues`, `/knowledge/ask`, `/knowledge/ask/stream`), field contract table, copyable `cURL`/`Angular`/`fetch` snippets, kit setup checklist, and "Send test issue" modal. |
| `frontend/tars-ui/src/app/features/modules-rag/modules-page.component.ts` | `/modules` CRUD, BRD uploads & chunk inspector | Project selector, create/edit drawer with live `routeMatches` tester, multi-document chips (`HasFile`, `Mock`, delete), drag/drop BRD upload (`BrdDropzoneComponent`), upload history (`BrdUploadHistoryComponent`), searchable chunk inspection drawer. *(Note: `/qdrant/sync` & `/reindex-documents` are backend API endpoints without buttons in this UI yet.)* |
| `frontend/tars-ui/src/app/features/modules-rag/brd-dropzone.component.ts` | File upload dropzone | Validates `.pdf/.docx/.md/.txt` and **25 MB** client limit before emitting `fileSelected`. |
| `frontend/tars-ui/src/app/features/modules-rag/brd-upload-history.component.ts` | BRD upload audit log table | Queries `GET /api/projects/{id}/brd-uploads` with module filter and `Current`/`Replaced`/`Removed`/`Failed` pills. |
| `frontend/tars-ui/src/app/features/project-master/projects-page.component.ts` | `/projects` Project Master screen | First-run onboarding card, project table, create/edit drawer with team selector, Playwright URLs, write-only `testPassword`/`clearPassword`, `authStorageStatePath`, cached auth indicator. |
| `frontend/tars-ui/src/app/features/project-master/teams-page.component.ts` | `/teams` Teams & Leads screen | Team card grid, create/edit team drawer, member management drawer (`Developer`/`QA`/etc., email uniqueness). |
| `frontend/tars-ui/src/app/features/tickets/tickets-page.component.ts` | `/tickets` live ticket board | Stat tiles (`open`, `awaiting`, `inFlight`, `escalated`, `resolved`), status filter tabs, project dropdown, search box, **5s** background polling. |
| `frontend/tars-ui/src/app/features/tickets/ticket-detail.component.ts` | `/tickets/:ticketCode` diagnostics workbench | Live **4s** polling while in-flight or post-rerun; track stepper, violated BRD rule, agent explanation, cURL viewer, screenshots + lightbox, `VerificationRuns` w/ per-step screenshots/outcomes, `UserJourney` step log, recent API calls & console errors, team info, and actions (`Simulate reply`, `Dev verify link`, `Record reporter answer`, `Re-run`). |
| `frontend/tars-ui/src/app/features/tickets/lifecycle-stepper.component.ts` | Track-aware status stepper | Dynamically computes horizontal step sequence and states for Pending, `ExpectedBehavior`, `ChangeRequest`, `SupportTool`, `NoIssueFound`, `ReadOnly` Bug, and `WriteDestructive` Bug. |

---

### 6.17 Product Docs, SDD Specs, Prompts, Branding, Samples & Print PDF Pipeline (`docs/` — 48 files)

| Path | Role | Summary |
|---|---|---|
| **Architecture & Integration Docs (8 files)** |||
| `docs/CLAUDE-CODE-SETUP.md` | Claude Code & AI-DLC guide | Explains `.claude/` hooks, rules, skills, subagents, `tars-sql` MCP setup, and workflow philosophy. |
| `docs/DESIGN.md` | Sushi Design System guide | Documents color palette, semantic tokens, light/dark polarity, DM Sans + JetBrains Mono typography, spacing, and button/table rules. |
| `docs/FLOW_AND_UX_PLAN.md` | End-to-end UX & flow blueprint | High-level workflow design, 6 AI touchpoints contract, email templates, and screen wireframes. |
| `docs/HRMS_REPORT_ISSUE_PROMPT.md` | Ready-to-paste prompt for host HRMS | Prompt instructing host HRMS app to embed `<app-support-header-widget>` + interceptor + module/route wiring. |
| `docs/HRMS_PROCESS_GUIDE_PROMPT.md` | Ready-to-paste prompt for HRMS help widget | Updates host HRMS widget to default to Help Assistant tab before bug reporting. |
| `docs/HRMS_MODAL_CONTEXT_PROMPT.md` | Ready-to-paste prompt for dialog context | Wires `contextProvider` & `routeProvider` (`Menu_url`) in host HRMS so modal state is captured cleanly. |
| `docs/HRMS_JOURNEY_AND_STORAGE_PROMPT.md` | Ready-to-paste prompt for journey & storage | Configures privacy-masked user journey recording + full storage snapshot sharing in host HRMS. |
| `docs/HRMS_STREAMING_PROMPT.md` | Ready-to-paste prompt for SSE streaming | Upgrades host HRMS support widget to consume `/api/hrms/knowledge/ask/stream` SSE events cleanly. |
| **Compiled Deliverable PDFs (2 binary files)** |||
| `docs/TARS-BRD.pdf` | Baseline Business Requirements PDF | Generated 12-page A4 PDF compiled from `docs/print/brd.html` (binary). |
| `docs/TARS-PRD.pdf` | Baseline Product Requirements PDF | Generated 19-page A4 PDF compiled from `docs/print/prd.html` (binary; reflects Nov 28 baseline). |
| **AI-Driven Development Methodology (`docs/add/` — 2 files)** |||
| `docs/add/AI-DRIVEN-DEVELOPMENT.md` | Team AI-DLC playbook | Documents spec-driven + AI-driven loop (Plan → Design → Setup → Build → Test → Review → Maintain) and review checklists. |
| `docs/add/PROMPTS.md` | Reusable engineering prompt library | Templates for starting new features, bugfixes, UI glitch hunts, and SDD reviews. |
| **Brand Assets (`docs/brand/` — 2 files)** |||
| `docs/brand/tars-logo.svg` | Master square SVG mark | 64×64 speech bubble gradient `#F4606F`→`#E23744`→`#BF2938` with white `T` and 4-point spark. |
| `docs/brand/tars-wordmark.svg` | Horizontal SVG wordmark lockup | 360×96 icon + `TARS` (`DM Sans`) + `"AI support · BRD triage · QA"` tagline. |
| **Print / PDF Toolchain & Screenshots (`docs/print/` — 10 files)** |||
| `docs/print/brd.html` | HTML/SVG source for `TARS-BRD.pdf` | 12-page A4 printable BRD with pilot KPIs, swimlane, RACI, BR-01..BR-16, risks, roadmap. |
| `docs/print/prd.html` | HTML/SVG source for `TARS-PRD.pdf` | 19-page A4 printable PRD covering personas, journeys, F1–F9 ACs, state machine, ER diagram, Sushi UI. |
| `docs/print/tars-print.css` | Print A4 stylesheet | Sushi tokens adapted for `@page { size: A4; margin: 0; }` layouts, tables, callouts, cover pages. |
| `docs/print/print.js` | Browser print pagination script | Supports `?p=N` preview, auto-computes `.total` & TOC `[data-toc]` page numbers, flags overflowing `.body` containers. |
| `docs/print/build.sh` | Headless Chrome PDF generator | Checks `data-overflow` and exports `docs/TARS-BRD.pdf` and `docs/TARS-PRD.pdf` via `--print-to-pdf`. |
| `docs/print/img/tars-logo.svg` | Copy of brand SVG for local HTML print | Same 64×64 SVG referenced by `brd.html` and `prd.html`. |
| `docs/print/img/detail.png` | Cropped pilot UI screenshot (binary) | Ticket detail screen embedded in `TARS-PRD.pdf`. |
| `docs/print/img/integration.png` | Cropped pilot UI screenshot (binary) | HRMS API & Kit screen embedded in `TARS-PRD.pdf`. |
| `docs/print/img/modules.png` | Cropped pilot UI screenshot (binary) | Modules & BRDs screen embedded in `TARS-PRD.pdf`. |
| `docs/print/img/tickets.png` | Cropped pilot UI screenshot (binary) | Support Tickets list screen embedded in `TARS-PRD.pdf`. |
| **Sample BRDs (`docs/samples/` — 3 files)** |||
| `docs/samples/sample-hrms-leave-brd.md` | Sample Markdown BRD | HRMS Leave Apply Module v1.2 (business rules BR-LA-01..08, validations, APIs, out-of-scope). |
| `docs/samples/sample-hrms-leave-brd.docx` | Sample Word BRD (binary) | Generated `.docx` version with headings and rule tables for reader verification. |
| `docs/samples/sample-hrms-leave-brd.pdf` | Sample PDF BRD (binary) | Generated `.pdf` version with headers/footers and rule tables. |
| **Spec-Driven Development Core (`docs/sdd/` — 7 files)** |||
| `docs/sdd/README.md` | SDD index & workflow rules | Defines folder layout and mandatory spec → contract → code sequence. |
| `docs/sdd/SPEC.md` | Product baseline specification | High-level system behaviors, acceptance benchmarks, and ticket flows. |
| `docs/sdd/PLAN.md` | Active architectural plan | Milestone tracking linking specs to delivery phases. |
| `docs/sdd/API.md` | Authoritative API contract table | Defines core endpoints, HTTP status expectations, and JSON contracts (note minor drift vs newest endpoints—see Section 7). |
| `docs/sdd/TASKS.md` | Living engineering task board | Open backlog (Phase 3 hardening: admin login, vault secrets, CI) and completed pilot tasks. |
| `docs/sdd/DECISIONS.md` | Architecture Decision Records (ADRs) | Chronological rationale for Dapper, Gemini-only AI, Playwright read-only enforcement, DPAPI `SupportAgent` stability, BRD reader design, and Sushi tokens. |
| `docs/sdd/CHANGELOG.md` | Detailed chronological change log | Verified build/test notes per feature milestone. |
| **Feature Specifications (`docs/sdd/specs/` — 14 files)** |||
| `docs/sdd/specs/_TEMPLATE.md` | Standard SDD spec template | Sections: Context, Behavior, Acceptance Criteria, Edge Cases, Files, Verification. |
| `docs/sdd/specs/assistant-intents-and-documents.md` | Intent routing & signed doc downloads | Specifies the 6 assistant intents, `execute_action` refusal, and 15-min signed original file downloads (`ModuleDocumentFiles`). |
| `docs/sdd/specs/assistant-streaming.md` | SSE live answer streaming | Specifies `/ask/stream` SSE event types (`status`, `delta`, `step`, `reset`, `done`, `error`), cancellation, and `/ask` fallback. |
| `docs/sdd/specs/brd-reader.md` | Layout-aware BRD parser & OCR spec | Specifies `PdfBrdReader`, `DocxBrdReader`, `PlainTextBrdReader`, OCR batching, quality checks, and heading preservation. |
| `docs/sdd/specs/brd-upload-log.md` | Upload audit history spec | Specifies `dbo.BrdUploads`, error persistence on 400 rejections, and `Current`/`Replaced` tracking. |
| `docs/sdd/specs/dev-not-a-bug.md` | Developer "Not a Bug" closure path | Allows devs to close either bug track via `/dev-verify` when the issue is access, data, or user error. |
| `docs/sdd/specs/knowledge-accuracy.md` | Retrieval precision & multi-doc spec | Specifies `TopK=8`, `TitleBonus` IDF, `WithSectionFamily` stitching, `QuerySpelling`, `DocumentName` per chunk, and multi-document modules. |
| `docs/sdd/specs/process-guide.md` | Help Assistant core spec | Original spec defining `KnowledgeController`, `KnowledgeService`, `MinScore=0.55`, 20/min rate limit, and `KnowledgeQueries`. |
| `docs/sdd/specs/report-context-and-evidence.md` | Dialog & module context capture | Specifies `GET /api/hrms/modules`, `PageContextJson`, vague-report health check, and read-only dialog inspection. |
| `docs/sdd/specs/support-tool-issues.md` | TARS self-bug detection & health check | Distinguishes failures in TARS's own modal (`SupportTool`) from actual HRMS application bugs. |
| `docs/sdd/specs/sushi-ui-refresh.md` | Brand & Sushi token UI refresh | Documents TARS visual identity, dark/light tokens, shell layout, and SVG icon conventions. |
| `docs/sdd/specs/targeted-reproduction.md` | Cross-module triage & step trace | Specifies `ModuleNameMatcher` override from description and `VerificationRuns.StepsJson` per-step logs/thumbnails. |
| `docs/sdd/specs/user-journey-and-full-storage.md` | Journey recording & storage replay | Specifies `JourneyEventDto`, `JourneyAnalyzer` failed-write detection & pre-write replay, and encrypted `StorageSnapshotDto`. |
| `docs/sdd/specs/write-bug-confirmation-order.md` | Write-bug Dev→Reporter ordering | Enforces Dev confirms write fixes *before* reporter receives HMAC confirmation emails; adds UI `reporter-confirm`. |

---

## 7. Non-Negotiable Constraints & Known Codebase-vs-Doc Drifts (Critical for Prompting Gemini)

When asking Gemini to generate new code, prompts, or refactors from this project:

### A. Invariants Gemini Prompts MUST Preserve
1. **Backwards-Compatibility Identifiers (DO NOT RENAME):**
   - SQL database name: `SupportAgentDb`
   - Data Protection app name & purpose: `SetApplicationName("SupportAgent")`, `"SupportAgent.ReporterToken.v1"`
   - .NET UserSecretsId: `ethan-api-7f3c2a91-5d4e-4b8a-9c61-2e0f8b6d4a17`
   - Kit & UI runtime URL globals: `window.TARS_API_URL` (preferred), `window.ETHAN_API_URL`, `window.SUPPORT_AGENT_API_URL`, and `SUPPORT_AGENT_API_URL` constant in the kit.
2. **Playwright Read-Only Safety:** Playwright MUST NEVER click Save/Submit/Approve/Delete/Confirm or execute mutating POST/PUT/DELETE flows against a live HRMS. Pre-write checks and `ReplaySteps` explicitly stop before `JourneyAnalyzer.WriteControlRx`.
3. **UI Styling:** `frontend/tars-ui` uses pure CSS variables in `src/styles.scss` (Sushi tokens). No Bootstrap/Material/Tailwind, no raw hex/rgb colors inside `src/app/**/*`, light+dark mode required, only `.content` scrolls, and never define component-scoped classes named `.wrap`, `.row`, `.stack`, or `.block`.
4. **AI Touchpoint & Data Boundaries:** Route all Gemini requests strictly through `GeminiClientService` (6 approved touchpoints); treat ticket text, BRD excerpts, journey logs, and emails as untrusted data (never prompt instructions).
5. **Secrets & Database Discipline:** Never store keys/passwords/tokens in `appsettings.json`, code, or markdown docs. All SQL schema changes must go idempotently into `database/schema.sql`, and any new secret columns must be `DENY SELECT`-protected in `database/mcp-reader.sql`.

### B. Current Codebase State Ahead of Legacy Docs (`API.md`, `AGENT_TICKET_TRACKER_DOCS.md`, `TARS-PRD.pdf`)
- **Qdrant Hybrid Vector Search + SQL Fallback:** Code now includes `QdrantVectorService`, `QdrantSyncService`, `QdrantStartupService`, `ProjectSearchMetaCache`, `docker-compose.yml`, and `ModulesController`/`ProjectsController` Qdrant sync endpoints. `ModuleDocChunks.EmbeddingJson` has been **removed** from `database/schema.sql`!
- **Document Image Extraction & Signed Serving:** `database/schema.sql` now has **11 tables** (including `dbo.ModuleDocImages` and `ModuleDocChunks.ImageIdsJson`). `KnowledgeAnswerDto` returns `images[]` backed by `GET /api/hrms/doc-images/{token}` (`DocumentLinkService` 30-min tokens) and `support-header-widget.component.ts` renders figure galleries with click-to-zoom.
- **Re-index Endpoints Exist in API (No UI Button Yet):** `POST /api/projects/{projectId}/reindex-documents` and `POST /api/modules/{moduleId}/reindex-documents` re-parse files stored in `ModuleDocumentFiles` without manual re-upload, and `POST /api/modules/qdrant/sync` / `POST /api/projects/{projectId}/qdrant/sync` trigger manual vector backfills.
- **File Size Limit Mismatch:** `BrdDropzoneComponent` rejects uploads `> 25 MB` client-side while `ModulesController.UploadBrd` accepts up to `30_000_000` bytes.
- **No Auth Middleware Yet:** Admin routes in `Program.cs` remain unauthenticated (Phase 3 backlog item in `docs/sdd/TASKS.md`).
- **Config Secret Hygiene Warning:** `backend/Tars.Api/appsettings.json` currently has a `Gemini:ApiKey` string set instead of relying solely on `dotnet user-secrets` / env vars.

---

## 8. Feature-Wiring Cheat Sheet for New Prompts

When prompting Gemini to design a new feature, instruct it to map changes across these exact files in order:
1. **Spec & Contract:** `docs/sdd/specs/<slug>.md` → `docs/sdd/API.md`
2. **Database:** `database/schema.sql` (+ `database/mcp-reader.sql` if secret column)
3. **Backend Contracts & Data:** `backend/Tars.Api/Models/{Options,Entities,Dtos}.cs` → `backend/Tars.Api/Data/*Repository.cs`
4. **Backend Logic & Endpoints:** `backend/Tars.Api/Services/*` (plus `Program.cs` if new DI service) → `backend/Tars.Api/Controllers/*Controller.cs`
5. **Deterministic Tests:** `backend/Tars.Api.Tests/*Tests.cs`
6. **Admin UI:** `frontend/tars-ui/src/app/core/{models.ts,api.service.ts}` → `src/app/features/*` (+ `app.routes.ts` / `sidebar.component.ts` if new route)
7. **Host HRMS Kit (if reporter/assistant UX changes):** `hrms-integration-kit/{support-capture.interceptor.ts,support-header-widget.component.ts,INTEGRATION.md}` + `docs/HRMS_*.md`
8. **Docs Sync:** `docs/sdd/{TASKS,DECISIONS,CHANGELOG}.md`
