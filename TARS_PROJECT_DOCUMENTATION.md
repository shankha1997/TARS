# TARS — Complete Project Architecture, Recent Changes & File Reference

> **Purpose of this document:** Self-contained, verified architectural reference, change record, and file-by-file inventory for the **TARS** repository (`d:\Projects\TARS`) across backend Clean Architecture (`Tars.Domain`, `Tars.Application`, `Tars.Infrastructure`, `Tars.Api`, `Tars.Api.Tests`), SQL Server database (`TarsChatbotStudioDb` with 10 tables, 3 TVPs, and 59 Stored Procedures), MCP tooling, Angular 22 Clean Architecture SPA (25 four-file components + Vitest specs), `.env` secret management, tests, and documentation.

---

## 1. New Changes Implemented (Architectural Pivot to AI Chatbot API Studio)

Commit `2976746` (`changes`, 110 files touched) transformed TARS from a single-workflow HRMS bug-triage/Playwright ticket tracker into a **Multi-Project, Zero-Hallucination AI Chatbot API Studio** grounded in uploaded SOPs, BRDs, PRDs, and technical guides.

### 1.1 Before → After Architectural Summary

| Dimension | Previous Baseline (Legacy Ticket Tracker) | New Implementation (Current Studio) |
|---|---|---|
| **Core Product** | HRMS bug intake, AI ticket triage, Playwright reproduction, SMTP/IMAP dev loop | Multi-project Chatbot API Studio (`/api/v1/projects/{projectCode}/chat` & `/chat/stream`) with Playground, History & Telemetry |
| **Knowledge Ingestion** | Module-first upload (`ModulesController`, single-file 25 MB dropzone) | Project-level, module-independent upload (`DocumentsController`) with **up to 50-file batch upload** (`30 MB/file`), auto-creating a hidden `'Project Knowledge'` default container via `ModuleRepository.GetOrCreateDefaultModuleIdAsync` |
| **Public Runtime API** | `/api/hrms/issues`, `/api/hrms/knowledge/ask(/stream)`, `/api/hrms/documents/{token}`, `/api/hrms/doc-images/{token}` | `/api/v1/projects/{projectCode}/chat`, `/chat/stream`, `/health`, `/api/v1/documents/{token}`, `/api/v1/doc-images/{token}` authenticated by `X-Project-Api-Key` (`tars_pk_...`) or `X-Tars-Playground: 1` |
| **AI Configuration** | Static `appsettings.json` / `user-secrets` only; fixed models; 6 touchpoints (incl. Ticket Triage & Email Classification) | Runtime **DPAPI-encrypted Gemini key** in `dbo.AiProviderSettings`, live model discovery (`/v1beta/models`), **`ModelCatalog`**, **4 Analysis Modes** (`Fast`, `Balanced`, `Deep`, `StrictVisual`), **Free/Paid/Custom** quota tiers, and **4 core AI operations** (`EmbedDocuments`, `EmbedQuery`/`Queries`, `OcrPdfPages`, `AnswerFromDocuments`) |
| **Vector Store** | Optional local Docker Qdrant (`docker-compose.yml`, `Qdrant:Enabled: false`) | **Qdrant Cloud** (`https://...aws.cloud.qdrant.io`, `Qdrant:Enabled: true`) with **DPAPI-encrypted API key** (`QdrantSettingsService`), strictly read-only `GET /collections` probes (`QdrantStartupService`, `GET/POST /api/vector/verify`), and automatic SQL lexical RAG fallback |
| **Telemetry & Chat Persistence** | Flat `KnowledgeQueries` single-turn log | Relational **`ChatSessions`** + **`ChatMessages`** (re-signing expired image/doc HMAC URLs on replay) + **`ApiUsageLogs`** (rolling 1-min RPM/TPM & daily UTC RPD quota tracking) |
| **Frontend UI** | Light-default **Sushi** theme; routes `/projects`, `/teams`, `/modules`, `/tickets`, `/integration`, `/dev-verify/:code` | Dark-first **"Obsidian Core"** theme + crisp Light Mode (`Space Grotesk` + `DM Sans` + `JetBrains Mono`); 7 routes: `/dashboard`, `/projects`, `/knowledge`, `/playground`, `/playground/:projectCode`, `/history`, `/settings` |
| **SQL Schema & MCP** | 11 tables (incl. `Teams`, `TeamMembers`, `SupportTickets`, `VerificationRuns`, `KnowledgeQueries`); 6 MCP tools | **10 tables** (retires legacy 5 tables + 6 `Projects` columns; adds `AiProviderSettings`, `ChatSessions`, `ChatMessages`, `ApiUsageLogs`); **5 MCP tools** (`tars_ticket*` replaced by `tars_usage_stats`) |

### 1.2 Newly Added Components

- **Backend Controllers (6 added):**
  - `ProjectChatbotController` (`/api/v1/projects/{projectCode}/chat`, `/chat/stream`, `/health`, `/documents/{token}`, `/doc-images/{token}`) — handles `X-Project-Api-Key` / `Bearer` / `X-Tars-Playground: 1` authorization and SSE streaming.
  - `DocumentsController` (`/api/projects/{projectId}/documents`, `/documents/batch`, `/chunks`, `/images`, `/uploads`, `/reindex-documents`) — project-scoped document CRUD, 50-file batch uploads, and re-indexing.
  - `AiSettingsController` (`GET/PUT /api/settings/ai`, `POST /api/settings/ai/validate`) — Gemini key management, live model discovery, global profiles, and custom RPM/RPD/TPM limits.
  - `VectorController` (`GET/PUT /api/vector/settings`, `POST /api/vector/settings/validate`, `GET/POST /api/vector/verify`, `POST /api/vector/sync`) — Qdrant Cloud settings, read-only connectivity verification, and cluster-wide vector backfill.
  - `ChatHistoryController` (`GET /api/chat-history`, `GET/PATCH/DELETE /api/chat-history/{sessionId}`, `DELETE /api/chat-history`) — paginated session search, replay, rename, delete, and clear.
  - `UsageController` (`GET /api/usage/summary?projectId=&days=7`) — per-model remaining quota and daily/project telemetry.
- **Backend Models, Data & Services (11 added):**
  - `Models/ModelCatalog.cs` — `AnalysisModes` (`Fast`, `Balanced`, `Deep`, `StrictVisual`), `QuotaTiers` (`Free`, `Paid`, `Custom`), and `ModelCatalog.BuiltIn` (`gemini-3.5-flash-lite`, `gemini-3.8-flash`, `gemini-3.6-flash`, `gemini-4-hydrogen`, `gemini-4-neon`, `gemini-4-carbon`, `gemini-embedding-001`).
  - `Data/AiSettingsRepository.cs`, `Data/ChatHistoryRepository.cs`, `Data/DashboardRepository.cs`, `Data/UsageRepository.cs`.
  - `Services/ChatRagService.cs` (1,648 lines) — replaces `KnowledgeService` with project-scoped strictness gating (`StrictnessThreshold + modeProfile.StrictnessAdjustment`), multi-turn `ConversationAnchor` (including single-container `"Project Knowledge"` doc isolation), parallel Qdrant queries (project-wide + anchored module + anchored docs), section-family stitching + `ShouldExpandDocument`, visual attachment fallback (`BuildAnswerImages`), and `ChatSessions`/`ChatMessages` persistence.
  - `Services/AiSettingsService.cs` — caches & DPAPI-protects Gemini keys (`"SupportAgent.AiProviderKey.v1"`), validates keys, and discovers live Gemini models.
  - `Services/QdrantSettingsService.cs` — DPAPI-protects Qdrant tokens (`"SupportAgent.QdrantApiKey.v1"`) with fallback precedence (`Candidate` → `UiDpapi` → `UserSecrets` → `Environment` → `Configuration`) and HTTPS/loopback URL validation.
  - `Services/ProjectKeyService.cs` — generates `tars_pk_...` keys, verifies SHA-256 hashes with constant-time comparison (`CryptographicOperations.FixedTimeEquals`), and DPAPI-encrypts keys (`"SupportAgent.ProjectApiKey.v1"`) for owner retrieval/rotation.
  - `Services/UsageTrackingService.cs` — extracts `usageMetadata`, logs `ApiUsageLogs`, manages per-model rate-limit cooldowns, and computes remaining RPM/RPD/TPM.
- **Database Tables (`database/schema.sql`):**
  - `dbo.AiProviderSettings` (stores DPAPI-encrypted Gemini and Qdrant keys + model/quota config).
  - `dbo.ChatSessions` (`UNIQUEIDENTIFIER` PK, `Source`: `'Playground'|'ExternalApi'`, token/message counters).
  - `dbo.ChatMessages` (stores `StepsJson`, `ImagesJson`, `SourcesJson`, `DocumentsJson`, `InScope`, `Reason`, `TopScore`, token breakdown, latency).
  - `dbo.ApiUsageLogs` (tracks `Operation`, `ModelId`, `PromptTokens`, `OutputTokens`, `TotalTokens`, `LatencyMs`, `Succeeded`, `HttpStatus`, `ErrorCode`).
  - `dbo.Projects` upgraded with `Description`, `ProjectApiKeyHash`, `ProjectApiKeyPrefix`, `ProjectApiKeyEnc`, `DefaultModel`, `DefaultAnalysisMode`, `StrictnessThreshold`, `IncludeVisualExamples`.
  - `dbo.ProjectModules` upgraded with optional `Description`, `Tags`, and nullable `RoutePattern`.
- **Frontend Views & Components (`frontend/tars-ui/`):**
  - Pages: `dashboard-page.component.ts` (`/dashboard`), `projects-page.component.ts` (`/projects`), `knowledge-page.component.ts` (`/knowledge`), `playground-page.component.ts` (`/playground`), `history-page.component.ts` (`/history`), `settings-page.component.ts` (`/settings`).
  - Shared/Feature Components: `ai-onboarding-banner.component.ts`, `chat-message-card.component.ts`, `snippet-viewer.component.ts` (cURL / JS Fetch SSE / Angular / C# snippets), plus rewritten `brd-dropzone.component.ts` (50-file queue + XHR upload progress bar) and `brd-upload-history.component.ts`.
- **Unit Tests:**
  - `backend/Tars.Api.Tests/PlatformStudioTests.cs` (covers `ProjectKeyService`, `UsageTrackingService`, `ModelCatalog`/`AnalysisModes`, and `DocumentsController` 50-file batch limits).

### 1.3 Key Upgrades to Retained Components

- **`GeminiClientService`:** Now resolves runtime API keys/models via `AiSettingsService`, records `ApiUsageLogs` for `Embed`, `Ocr`, `Chat`, and `ChatStream` (estimating embedding tokens `chars / 4` when `usageMetadata` is absent), honors per-mode `MaxOutputTokens`, increases `ChatModelTimeoutSeconds` from `10s` to `12s`, and integrates `UsageTrackingService` 15-min daily exhaustion cooldowns.
- **`QdrantVectorService` & `QdrantStartupService`:** Uses `QdrantSettingsService` for dynamic cluster/key resolution, replaces the `section_family` payload index with `has_gemini` (`bool`), adds `DeleteByProjectDocumentAsync` and strictly read-only probes (`VerifyConnectivityAsync`, `GetReadOnlyStatusAsync`, `DescribeFailure` with secret redaction), and ensures startup never mutates Qdrant collections automatically.
- **`DocumentImageRepository` & `BrdDocumentReader`:** Added `GetByProjectAsync(projectId, documentName)` for project-level visual inspection and passed `projectId` into OCR calls so OCR usage is attributed in `ApiUsageLogs`.
- **`DocumentLinkService`:** Updated signed URL output paths from `/api/hrms/...` to `/api/v1/documents/{token}` and `/api/v1/doc-images/{token}`.
- **`QuerySpelling` & `MultiTurnConversationTests`:** Enhanced `QuerySpelling` to index hyphenated compound terms (e.g., `off-role` matching `offrole`) and added unit tests covering single-container (`"Project Knowledge"`) document anchoring and Qdrant `document_name` filtering.
- **`DashboardController` & `ProjectsController`:** Rebuilt around AI/Qdrant/usage health, per-project `tars_pk_...` key issuance/reveal/rotation, and `/vector/sync`.
- **`database/mcp-reader.sql` & `tools/mcp/tars-sql/server.mjs`:** Updated `DENY SELECT` columns to `AiProviderSettings(ApiKeyEnc)` and `Projects(ProjectApiKeyEnc, ProjectApiKeyHash)`, and replaced ticket MCP tools with `tars_usage_stats`.
- **Frontend Styling & Shell (`styles.scss`, `index.html`, `theme.service.ts`, `sidebar.component.ts`, `topbar.component.ts`, `shell.component.ts`):** Introduced dark-first **"Obsidian Core"** palette (`--accent: #22D3EE` cyan + `--accent-2: #6366F1` indigo), `Space Grotesk` display headings, live topbar active-model RPD gauge, and first-run Gemini API key onboarding banner/modal.

### 1.4 Retired & Removed Features

The following subsystems were removed in commit `2976746`:
- **Ticket Triage & Dev/Reporter Confirmation:** `HrmsIssuesController`, `TicketsController`, `TeamsController`, `TeamRepository`, `TicketRepository`, `KnowledgeRepository`, `TicketWorkflowService`, `SupportToolSignals`, `JourneyAnalyzer`, `HmacTokenService`, `ReporterTokenService`, `SupportTriageWorker`, `TicketJobQueue`, `wwwroot/screenshots/`, and UI views `tickets/`, `dev-verify/`, `project-master/`, `hrms-api/`, `curl-viewer.component.ts`, `ticket-meta.ts`, `route-match.ts`.
- **Playwright Browser Automation & Email Transport:** `PlaywrightRunnerService`, `EmailService`, `EmailPollingWorker`, plus `Microsoft.Playwright` and `MailKit` NuGet dependencies.
- **Legacy Module-Centric & HRMS Kit Artifacts:** `ModulesController`, `HrmsDocumentsController`, `KnowledgeController`, `KnowledgeService`, UI `modules-rag/`, `hrms-integration-kit/` (`INTEGRATION.md`, `support-capture.interceptor.ts`, `support-header-widget.component.ts`), and `docker-compose.yml` (superseded by Qdrant Cloud).
- **SQL Tables & Columns Dropped by `database/schema.sql`:** `dbo.VerificationRuns`, `dbo.SupportTickets`, `dbo.KnowledgeQueries`, `dbo.TeamMembers`, `dbo.Teams`, `FK_Projects_Teams`, and `Projects` columns `BaseUrl`, `LoginUrl`, `TestUsername`, `TestPassword`, `AuthStorageStatePath`, `TeamId`.

---

## 2. Quick-Start Context Block for AI / Developer Prompts

**Product Identity:** **TARS** (*Multi-Project AI Chatbot API Studio*, evolved from internal names *SupportAgent* → *Ethan* → *TARS*) is an enterprise-ready, zero-hallucination **AI Chatbot API & RAG Studio**. Teams create isolated chatbot projects, upload project SOPs/BRDs/PRDs/manuals, inspect extracted chunks and visual diagrams, test streaming answers in the built-in Playground, monitor per-model token quotas, and integrate `/api/v1/projects/{projectCode}/chat` (or `/chat/stream`) into external applications via `X-Project-Api-Key`.

**Core Capabilities:**
1. **Multi-Project Authenticated Chatbot API + SSE Streaming (`ProjectChatbotController` + `ChatRagService`):**
   - Exposes `POST /api/v1/projects/{projectCode}/chat` (blocking JSON) and `POST /api/v1/projects/{projectCode}/chat/stream` (Server-Sent Events: `status`, `delta`, `step`, `images`, `sources`, `reset`, `done`, `error`), plus `GET /api/v1/projects/{projectCode}/health`.
   - Authenticates external clients via `X-Project-Api-Key: tars_pk_...` (or `Authorization: Bearer tars_pk_...`) verified with SHA-256 + `CryptographicOperations.FixedTimeEquals`; internal Playground requests use `X-Tars-Playground: 1`.
   - Resolves model & retrieval strictness dynamically across 4 **Analysis Modes** (`Fast`, `Balanced`, `Deep`, `StrictVisual`) and project/global overrides.
2. **Zero-Hallucination Hybrid Vector Retrieval + Visual SOP Evidence:**
   - Queries **Qdrant Cloud** (`tars_brd_chunks`, `gemini` 768-d + `mock` 256-d named Cosine vectors) across project-wide, active-module, and anchored-document scopes in parallel, with automatic fallback to in-memory SQL lexical scoring (`MockEmbed`).
   - Applies deterministic score gating (`Project.StrictnessThreshold + modeProfile.StrictnessAdjustment`), mock hash-collision checks (`HasMockLexicalEvidence`), domain-scoped typo correction (`QuerySpelling`, including hyphenated compounds), multi-turn conversation anchoring (`ResolveConversationAnchor`), section-family stitching (`WithSectionFamilyAsync`), and document expansion (`ShouldExpandDocument`).
   - Returns grounded answers, ordered workflow steps (`≤20`), citations (`[Document · Section · p. X–Y]`), extracted diagrams/screenshots (`ChatImageDto` with 30-min HMAC URLs `/api/v1/doc-images/{token}`), and referenced or requested original files (`ChatDocumentDto` with 15-min HMAC URLs `/api/v1/documents/{token}`).
   - Strictly refuses out-of-scope questions, prompt injections, and live-action requests (`execute_action` / `action_status`).
3. **Module-Independent Batch Knowledge Base (`DocumentsController` + `Services/Brd/`):**
   - Upload up to **50 files per batch** (`.pdf`, `.docx`, `.md`, `.txt`, ≤30 MB each) directly to a project via `POST /api/projects/{projectId}/documents/batch`.
   - Extracts layout-aware text, merged wrapped table rows, section breadcrumbs (`"Parent › Child"`), Gemini OCR on scanned/garbled PDF pages (`≤40` pages/upload), and embedded PNG/JPEG diagrams (`ModuleDocImages`, stripping icons `<140×100` px / `<4096` B and repeated `≥3`-page logos/watermarks).
   - Stores original uploaded binaries in `ModuleDocumentFiles` and reuses unchanged Qdrant Gemini vectors on re-upload (`RagDocumentService.IndexAsync`).
4. **Chat History Replay, AI Settings & Live Quota Telemetry:**
   - Every Playground and External API turn persists in `ChatSessions` + `ChatMessages`, with freshly re-signed image and document URLs when replayed via `GET /api/chat-history/{sessionId}` or resumed in Playground.
   - `AiSettingsService` & `QdrantSettingsService` encrypt Gemini and Qdrant Cloud API keys at rest via Windows DPAPI inside `dbo.AiProviderSettings`.
   - `UsageTrackingService` records every `Embed`, `Ocr`, `Chat`, and `ChatStream` call in `dbo.ApiUsageLogs`, tracks 15-min daily-quota cooldowns, and computes remaining RPM/RPD/TPM across `Free`, `Paid`, and `Custom` tiers.

---

## 3. Architecture, Runtime Topology & Tech Stack

| Layer | Technology / Details | Runtime Endpoint / Target |
|---|---|---|
| **Backend API** | ASP.NET Core Web API (`.NET 10.0`), C#, Controllers, Dapper `2.1.100`, `Microsoft.Data.SqlClient` `8.0.0`, `Swashbuckle.AspNetCore` `11.0.1` | `http://localhost:5055` (`/swagger`, `/` redirects to `/swagger`) |
| **Database** | SQL Server 2019 / 2022 / 2025 (`localhost\SQLEXPRESS` / `localhost\MSSQLSERVER01`, DB `TarsChatbotStudioDb`), **10 tables**, **3 TVPs**, **59 `dbo.usp_*` Stored Procedures**, zero inline SQL in C# | Configured via `.env` `CONNECTION_STRING` (`Database=TarsChatbotStudioDb`) |
| **Vector Store** | Qdrant Cloud REST (`QdrantVectorService`, `Qdrant:Enabled` defaults `true`), collection `tars_brd_chunks`, named Cosine vectors: `gemini` (`768-d`) & `mock` (`256-d`), 4 payload indexes (`project_id`, `module_id`, `document_name`, `has_gemini`); automatic SQL lexical fallback | Configured via UI DPAPI (`AiProviderSettings`) or `.env` (`QDRANT_URL`, `QDRANT_API_KEY`) / `user-secrets` |
| **AI Provider** | Google Gemini REST API (`generativelanguage.googleapis.com/v1beta/models/`) via `GeminiClientService` (`MockGemini` offline fallback built-in) + model discovery in `AiSettingsService` | **4 core operations** (`EmbedDocuments`, `EmbedQuery`/`Queries`, `OcrPdfPages`, `AnswerFromDocuments`) + `/v1beta/models` key validation |
| **Document Ingestion** | `PdfPig` `0.1.16` + `DocumentFormat.OpenXml` `3.5.1` + custom text/OCR/image pipeline (`Services/Brd/`) | Supports `.pdf` (text + scanned/garbled OCR), `.docx`, `.md`, `.txt` (≤30 MB/file, up to 50 files/batch) |
| **Admin Studio SPA** | Angular `^22.3.0` standalone components, signals, zoneless change detection, `OnPush`, reactive/template forms, **"Obsidian Core"** dark-first CSS tokens + Light Mode (`src/styles.scss`) | `http://localhost:4200` (`.claude/launch.json`) |
| **Dev Tooling & MCP** | Claude Code config (`.claude/` hooks/rules/skills/agents) + Node stdio MCP server `tars-sql` backed by PowerShell + SQL user `tars_mcp_reader` | Local shared memory `lpc:localhost\MSSQLSERVER01` (5 read-only MCP tools) |

---

## 4. Database Schema (`database/schema.sql`) — 10 Tables

All persistence uses raw parameterized T-SQL via Dapper (`IDbConnectionFactory`); there are zero stored procedures and no EF Core migrations.

### 4.1 Active Tables (10)

| # | Table | PK | Key Columns | Foreign Keys / Relationships | Indexes & Constraints |
|---|---|---|---|---|---|
| 1 | `dbo.AiProviderSettings` | `SettingId` (`INT IDENTITY`) | `Provider` (`'Gemini'` \| `'Qdrant'`), **`ApiKeyEnc`** *(denied to MCP)*, `ApiKeyLast4`, `DefaultModel`, `DefaultAnalysisMode`, `EmbeddingModel`, `QuotaTier`, `ModelLimitsJson` *(custom limits for Gemini; cluster overrides JSON for Qdrant)*, `IsValidated`, `LastValidatedAt`, `UpdatedAt` | Standalone | `PK_AiProviderSettings`, `UQ_AiProviderSettings_Provider` |
| 2 | `dbo.Projects` | `ProjectId` (`INT IDENTITY`) | `ProjectCode` (`NVARCHAR(80)`, `UNIQUE`), `ProjectName`, `Description`, **`ProjectApiKeyHash`** *(denied to MCP)*, `ProjectApiKeyPrefix`, **`ProjectApiKeyEnc`** *(DPAPI; denied to MCP)*, `DefaultModel`, `DefaultAnalysisMode`, `StrictnessThreshold` (`0.55`), `IncludeVisualExamples` (`1`), `IsActive`, `CreatedAt`, `UpdatedAt` | Parent of `ProjectModules`, `ChatSessions`, `ApiUsageLogs` | `PK_Projects`, `UQ_Projects_Code` |
| 3 | `dbo.ProjectModules` | `ModuleId` (`INT IDENTITY`) | `ProjectId`, `ModuleName`, `Description`, `Tags`, `RoutePattern` *(nullable)*, `BrdFileName`, `ChunkCount`, `BrdPageCount`, `BrdOcrPages`, `UploadedAt` | FK → `Projects(ProjectId) ON DELETE CASCADE` | `PK_ProjectModules`, `IX_ProjectModules_Project` |
| 4 | `dbo.ModuleDocChunks` | `ChunkId` (`INT IDENTITY`) | `ModuleId`, `ChunkIndex`, `SectionTitle`, `ChunkText`, `StartPage`, `EndPage`, `DocumentName`, `ImageIdsJson` *(legacy `EmbeddingJson` dropped by `schema.sql`)* | FK → `ProjectModules(ModuleId) ON DELETE CASCADE` | `PK_ModuleDocChunks`, `IX_ModuleDocChunks_Module`, `IX_ModuleDocChunks_Document` |
| 5 | `dbo.ModuleDocImages` | `ImageId` (`INT IDENTITY`) | `ModuleId`, `DocumentName`, `PageNumber`, `FigureOrder`, `SectionTitle`, `SectionFamily`, `Caption`, `ContentType`, `Width`, `Height`, `Sha256` (`CHAR(64)`), `Content` (`VARBINARY(MAX)`), `UploadedAt` | FK → `ProjectModules(ModuleId) ON DELETE CASCADE` | `PK_ModuleDocImages`, `IX_ModuleDocImages_Module_Doc`, `IX_ModuleDocImages_Family` |
| 6 | `dbo.ModuleDocumentFiles` | `FileId` (`INT IDENTITY`) | `ModuleId`, `FileName`, `ContentType`, `SizeBytes`, `Sha256`, `Content` (`VARBINARY(MAX)`), `UploadedAt` | FK → `ProjectModules(ModuleId) ON DELETE CASCADE` | `PK_ModuleDocumentFiles`, `UQ_ModuleDocumentFiles_Module_File(ModuleId, FileName)` |
| 7 | `dbo.BrdUploads` | `UploadId` (`INT IDENTITY`) | `ModuleId`, `FileName`, `FileSizeBytes`, `Status` (`Indexed\|Failed`), `Error`, `PageCount`, `OcrPages`, `SkippedPages`, `ChunkCount`, `EmbeddingMode`, `WarningsJson`, `UploadedAt` | FK → `ProjectModules(ModuleId) ON DELETE CASCADE` | `PK_BrdUploads`, `IX_BrdUploads_Module(ModuleId, UploadedAt DESC)` |
| 8 | `dbo.ChatSessions` | `SessionId` (`UNIQUEIDENTIFIER DEFAULT NEWID()`) | `ProjectId`, `ModuleId` *(nullable; nulled on module delete)*, `Title`, `Source` (`'Playground'\|'ExternalApi'`), `ModelUsed`, `AnalysisMode`, `MessageCount`, `TotalTokens`, `CreatedAt`, `UpdatedAt` | FK → `Projects(ProjectId) ON DELETE CASCADE` | `PK_ChatSessions`, `IX_ChatSessions_Project_Updated(ProjectId, UpdatedAt DESC)` |
| 9 | `dbo.ChatMessages` | `MessageId` (`BIGINT IDENTITY`) | `SessionId`, `Role` (`'user'\|'assistant'`), `Content`, `StepsJson`, `ImagesJson`, `SourcesJson`, `DocumentsJson`, `InScope`, `Reason`, `TopScore`, `ModelUsed`, `AnalysisMode`, `PromptTokens`, `OutputTokens`, `TotalTokens`, `LatencyMs`, `CreatedAt` | FK → `ChatSessions(SessionId) ON DELETE CASCADE` | `PK_ChatMessages`, `IX_ChatMessages_Session(SessionId, CreatedAt ASC)` |
| 10 | `dbo.ApiUsageLogs` | `UsageId` (`BIGINT IDENTITY`) | `ProjectId` *(nullable)*, `SessionId` *(nullable)*, `Operation` (`Embed\|Ocr\|Chat\|ChatStream`), `ModelId`, `PromptTokens`, `OutputTokens`, `TotalTokens`, `LatencyMs`, `Succeeded`, `HttpStatus`, `ErrorCode`, `CreatedAt` | FK → `Projects(ProjectId) ON DELETE SET NULL` | `PK_ApiUsageLogs`, `IX_ApiUsageLogs_Created_Model(CreatedAt DESC, ModelId)` |

### 4.2 Idempotent Upgrade & SQL MCP Security

- **Schema Retirement (`database/schema.sql`):** Safely drops legacy tables `VerificationRuns`, `SupportTickets`, `KnowledgeQueries`, `TeamMembers`, `Teams` (and `FK_Projects_Teams`), drops legacy Playwright/Team columns on `dbo.Projects` (`BaseUrl`, `LoginUrl`, `TestUsername`, `TestPassword`, `AuthStorageStatePath`, `TeamId`), widens `ProjectCode` to `NVARCHAR(80)`, and drops `ModuleDocChunks.EmbeddingJson` if present.
- **SQL MCP Security (`database/mcp-reader.sql`):** Login-less user `tars_mcp_reader` is a member of `db_datareader` with explicit `DENY SELECT` on `dbo.AiProviderSettings(ApiKeyEnc)` and `dbo.Projects(ProjectApiKeyEnc, ProjectApiKeyHash)`.

---

## 5. Complete API & Streaming Surface

**Auth & Rate-Limiting Notes:**
- **Public Project Chatbot (`/api/v1/projects/{projectCode}/chat` and `/chat/stream`):** Requires `X-Project-Api-Key: tars_pk_...` (or `Authorization: Bearer tars_pk_...`), or internal Playground header `X-Tars-Playground: 1`. Missing/invalid keys return `401 Unauthorized`; inactive projects return `409 Conflict`.
- **Studio Management Endpoints (`/api/*`):** No admin login/JWT middleware is wired in `Program.cs` yet; relies on CORS (`AllowedCorsOrigins` + loopback/`.localhost`), DPAPI key encryption, and HMAC-SHA256 signed asset tokens.
- **Rate Limits (`Program.cs`):** Fixed-window per-IP limiters: `"chatbot"` (`Knowledge:RateLimitPerMinute`, default `30/min`) and `"doc-images"` (`120/min`). Exceeded limits return JSON `429` (`ApiError`).

| Method & Route | Controller | Request / Query / Limits | Response / Side Effects |
|---|---|---|---|
| `GET /` | `Program.cs` | — | Redirects to `/swagger` (excluded from OpenAPI) |
| **Public Project Chatbot API** ||||
| `POST /api/v1/projects/{projectCode}/chat` | `ProjectChatbotController` | `ChatRequestDto` (`128 KB` limit, `chatbot` rate limit) | `200` `ChatResponseDto` (persists session/turn in `ChatSessions` + `ChatMessages`); `400`/`401`/`404`/`409`/`429` |
| `POST /api/v1/projects/{projectCode}/chat/stream` | `ProjectChatbotController` | `ChatRequestDto` (`128 KB` limit, `chatbot` rate limit) | `200 text/event-stream` (`status`, `delta`, `step`, `images`, `sources`, `reset`, `done`, `error`); pre-stream errors return JSON `400`/`401`/`404`/`409`/`429` |
| `GET /api/v1/projects/{projectCode}/health` | `ProjectChatbotController` | — | `200` `ProjectHealthDto` (doc/chunk/image totals, active model/mode, live Qdrant connection & point count); `404` |
| `GET /api/v1/documents/{token}` | `ProjectChatbotController` | Signed 15-min token (`chatbot` limit) | `200` original binary (`inline`, `private, no-store`); `404` invalid/inactive; `410` expired; `429` |
| `GET /api/v1/doc-images/{token}` | `ProjectChatbotController` | Signed 30-min token (`doc-images` limit, 120/min) | `200` PNG/JPEG bytes (`private, max-age=900`); `404` invalid/inactive; `410` expired; `429` |
| **Dashboard, Vector & Usage Telemetry** ||||
| `GET /api/dashboard/summary` | `DashboardController` | — | `200` `DashboardSummaryDto` (entity counts, live Qdrant Cloud read-only status, AI status, today's usage & active-model remaining RPD) |
| `GET /api/vector/settings` | `VectorController` | — | `200` `VectorSettingsDto` (`provider`, `enabled`, `endpoint`, `collectionName`, `hasToken`, `tokenLast4`, `tokenSource`, `isValidated`) |
| `PUT /api/vector/settings` | `VectorController` | `VectorSettingsUpdateDto` | `200` updated `VectorSettingsDto` (encrypts token via DPAPI, resets collection ensured flag); `400` invalid HTTPS/loopback URL |
| `POST /api/vector/settings/validate` | `VectorController` | `VectorTokenValidateDto` | `200` `VectorVerifyResultDto` (strictly read-only `GET /collections` probe on candidate or active settings) |
| `GET /api/vector/verify`, `POST /api/vector/verify` | `VectorController` | — | `200` `VectorVerifyResultDto` (read-only Qdrant Cloud check + error categorization & secret redaction) |
| `POST /api/vector/sync` | `VectorController` | — | `200` `VectorSyncResultDto` across all projects; `409` if unconfigured; `401`/`403`/`502`/`503` on Qdrant error |
| `GET /api/usage/summary` | `UsageController` | `?projectId=&days=7` (`1–90`) | `200` `UsageSummaryDto` (totals, per-model RPM/RPD/TPM remaining & cooldowns, daily SVG series, per-project breakdown) |
| **AI Settings & Projects** ||||
| `GET /api/settings/ai` | `AiSettingsController` | — | `200` `AiSettingsDto` (masked key status, active defaults, `availableModels[]`, `analysisModes[]`, custom limits) |
| `PUT /api/settings/ai` | `AiSettingsController` | `AiSettingsUpdateDto` | `200` updated `AiSettingsDto` (encrypts new key via DPAPI or clears it; updates model/mode/tier/limits) |
| `POST /api/settings/ai/validate` | `AiSettingsController` | `AiKeyValidateDto?` | `200` `AiKeyValidationResultDto` (probes `GET /v1beta/models?pageSize=100`, discovers live models, updates validation state) |
| `GET /api/projects`, `/{projectId}` | `ProjectsController` | — | `200` `ProjectDto[]` / `ProjectDto` (never exposes plaintext API key; includes doc/chunk/image/session counts) |
| `POST /api/projects` | `ProjectsController` | `ProjectUpsertDto` | `201` `ProjectCreatedDto` (`project` + one-time plaintext `tars_pk_...` key); `400`/`409` |
| `PUT /api/projects/{projectId}` | `ProjectsController` | `ProjectUpsertDto` | `200` `ProjectDto`; `400`/`404`/`409` |
| `GET /api/projects/{projectId}/api-key` | `ProjectsController` | — | `200` `ProjectApiKeyDto` (DPAPI-decrypted key for owner copy); `404`/`409` |
| `POST /api/projects/{projectId}/rotate-api-key` | `ProjectsController` | — | `200` `ProjectApiKeyDto` (generates fresh `tars_pk_...` key & invalidates previous hash); `404` |
| `DELETE /api/projects/{projectId}` | `ProjectsController` | — | `204` (cascades SQL, invalidates `ProjectSearchMetaCache`, deletes Qdrant project points); `404` |
| `POST /api/projects/{projectId}/vector/sync` | `ProjectsController` | — | `200` `VectorSyncResultDto` for one project; `404`/`409` |
| **Knowledge Base Documents & Chat History** ||||
| `GET /api/projects/{projectId}/documents` | `DocumentsController` | — | `200` `ModuleDocumentDto[]` merged with `HasFile` binary presence; `404` |
| `POST /api/projects/{projectId}/documents` | `DocumentsController` | `multipart/form-data` `file` (≤30 MB) | `200` `BrdUploadResultDto` (reads PDF/DOCX/MD/TXT, OCRs, extracts images, chunks, embeds, saves SQL + Qdrant + `BrdUploads`); `400`/`404` |
| `POST /api/projects/{projectId}/documents/batch` | `DocumentsController` | `multipart/form-data` `files[]` (`1–50` files, ≤30 MB each, ≤1.5 GB total) | `200` `BatchBrdUploadResultDto` (`totalFiles`, `uploadedCount`, `failedCount`, `totalChunks`, `totalImages`, `results[]`, `errors[]`); `400`/`404` |
| `DELETE /api/projects/{projectId}/documents` | `DocumentsController` | `?fileName=` | `204` (removes chunks, images, stored file across project containers, updates cache & Qdrant); `400`/`404` |
| `GET /api/projects/{projectId}/chunks` | `DocumentsController` | `?documentName=` | `200` `ChunkDto[]`; `404` |
| `GET /api/projects/{projectId}/images` | `DocumentsController` | `?documentName=` | `200` `ModuleImageDto[]` with fresh 30-min signed `url`; `404` |
| `GET /api/projects/{projectId}/uploads` *(alias `/brd-uploads`)* | `DocumentsController` | — | `200` `BrdUploadLogDto[]` (`IsCurrent` / `IsReplaced` / `Failed` status); `404` |
| `POST /api/projects/{projectId}/reindex-documents` | `DocumentsController` | `?fileName=` (optional) | `200` `ReindexDocumentsResultDto` (re-parses binaries from `ModuleDocumentFiles`, logs `BrdUploads`); `404` |
| `GET /api/chat-history` | `ChatHistoryController` | `?projectId=&search=&source=&page=1&pageSize=30` | `200` `ChatSessionPageDto` |
| `GET /api/chat-history/{sessionId}` | `ChatHistoryController` | — | `200` `ChatSessionDetailDto` with freshly re-signed image & document URLs; `404` |
| `PATCH /api/chat-history/{sessionId}` | `ChatHistoryController` | `ChatSessionRenameDto` (`{ title }`) | `204`/`400`/`404` |
| `DELETE /api/chat-history/{sessionId}`, `DELETE /api/chat-history` | `ChatHistoryController` | optional `?projectId=` on bulk delete | `204` (`{sessionId}`) / `404`, or `200 { deleted }` (bulk clear) |

---

## 6. AI Design, Model Catalog, Analysis Modes & RAG Pipeline

### 6.1 Gemini Operations (`GeminiClientService.cs` & `AiSettingsService.cs`)
1. **`EmbedDocumentsAsync`**: `models/{EmbeddingModel}:batchEmbedContents` (`RETRIEVAL_DOCUMENT`, 768-d, batch `100`, `150s` wait budget, up to `4` attempts, fallback 256-d `MockEmbed` FNV-1a). Records `"Embed"` usage (estimating tokens `chars / 4` if `usageMetadata` omitted).
2. **`EmbedQueryAsync` / `EmbedQueriesAsync`**: `:batchEmbedContents` (`RETRIEVAL_QUERY`, 768-d, fast fallback to `MockEmbed`). Records `"Embed"` usage.
3. **`OcrPdfPagesAsync`**: Multimodal PDF `:generateContent` (`OcrModel` `gemini-3.5-flash-lite` → `DefaultModel` → `FallbackModels`), 4 pages/request mini-PDFs, `≤40` pages/upload, `≤15 MB`/batch (`OcrMaxBatchBytes`). Records `"Ocr"` usage.
4. **`AnswerFromDocumentsAsync`**: `:generateContent` (`GenerateJsonAsync`) or `:streamGenerateContent?alt=sse` (`StreamJsonAsync`) using candidate chain `[preferredModel, modeProfile.DefaultModel, rt.DefaultModel, ..FallbackModels]`, `12s` model timeout (`ChatModelTimeoutSeconds`), `temperature: 0.1`, `maxOutputTokens` from `AnalysisModes`, JSON schema `{intent, inScope, answer, steps[], images[], usedSources[], documents[]}` with incremental `GuideJsonPeek` streaming and section-passage fallback (`≤4000` chars). Records `"Chat"` / `"ChatStream"` usage.
5. **Key Validation & Discovery (`AiSettingsService.ValidateKeyAsync`)**: Read-only `GET /v1beta/models?pageSize=100` listing models supporting `generateContent` or `embedContent`.

Any HTTP `429` containing `"PerDay"` parks that model in `UsageTrackingService` cooldown for **15 minutes** (`ExhaustedFor`).

### 6.2 Built-In Model Catalog & Analysis Modes (`ModelCatalog.cs`)

| Analysis Mode | Default Model | `TopK` | `SectionFamilyMaxExtra` | `MaxVisuals` | `MaxOutputTokens` | `StrictnessAdjustment` |
|---|---|---|---|---|---|---|
| `Fast` | `gemini-3.5-flash-lite` | `6` | `6` | `4` | `4096` | `0.00` |
| `Balanced` *(default)* | `gemini-3.8-flash` | `8` | `10` | `6` | `8192` | `0.00` |
| `Deep` | `gemini-4-hydrogen` | `12` | `12` | `8` | `12288` | `-0.02` |
| `StrictVisual` (`Precision`) | `gemini-4-neon` | `14` | `12` | `8` | `12288` | `+0.03` |

Built-in `ModelCatalog.BuiltIn` also includes `gemini-3.6-flash` (Balanced fallback), `gemini-4-carbon` (Frontier · Deep Audit), and `gemini-embedding-001` (768-d vectors), each with pre-seeded **Free** and **Paid** `RPM`/`RPD`/`TPM` limits (plus `Custom` overrides stored per provider in `dbo.AiProviderSettings.ModelLimitsJson`).

### 6.3 ChatRagService Retrieval & Grounding Pipeline
1. **Score Gate Calculation:** `strictGate = Clamp(project.StrictnessThreshold + modeProfile.StrictnessAdjustment, 0.35, 0.88)` (mock gate `0.16–0.45`).
2. **History Normalization & Anchoring:** Loads up to 10 recent turns (from `dto.History` or `ChatHistoryRepository` via `SessionId`), drops `OutOfScope` turns and `IsTrivialFiller`, corrects typos via `QuerySpelling.Correct`, detects explicit module switches (`DetectExplicitModule`), and resolves `ConversationAnchor` (stopping at topic/clarify boundaries in single-container `"Project Knowledge"` projects so unrelated documents do not bleed in).
3. **Parallel Qdrant Search (with SQL Fallback):** Embeds `[asked]` (plus follow-up contextualized query if anchored) and queries Qdrant across `gemini` (`has_gemini=true`) and `mock` (`has_gemini=false`) spaces for project-wide, anchored-module, and up to 2 anchored-document scopes (`QueryQdrantCandidatesAsync`). Falls back to `RetrieveViaSqlAsync` if Qdrant is disabled, unconfigured, or unreachable.
4. **Deterministic Refusal & Safety:** Rejects borderline scores (`GateMargin < 0` or mock hash collisions without `HasMockLexicalEvidence`), handles `document_request` via `DocumentMatcher`, refuses `execute_action` / `action_status` via `IntentRules` + prompt rules, expands section families (`WithSectionFamilyAsync`) + document context (`ShouldExpandDocument`), and guarantees visual diagrams via `BuildAnswerImages`.

---

## 7. Complete File-by-File Inventory & Role Reference (202 Tracked Files)

> All paths are relative to `d:\Projects\TARS`.

### 7.1 Root Configuration & Top-Level Documentation

| File | Role | Key Details & Relationships |
|---|---|---|
| `.gitignore` | Git exclusion policy | Ignores build artifacts (`**/bin/`, `**/obj/`, `frontend/**/dist/`, `.angular/`, `node_modules/`), sensitive runtime folders (`backend/**/logs/`, `auth/`, `keys/`), local overrides (`appsettings.*.local.json`, `.claude/settings.local.json`, `.env`, `.env.*`), while explicitly preserving `!.env.example`. |
| `.env.example` | Root environment template | Documents `CONNECTION_STRING`, `GEMINI_API_KEY`, `QDRANT_URL`, `QDRANT_API_KEY`, and `APP_HMAC_SECRET` placeholders for local `.env` configuration. |
| `.mcp.json` | MCP client server manifest | Registers stdio MCP server `tars-sql` launched via `node tools/mcp/tars-sql/server.mjs` (referenced by `.claude/settings.json`). |
| `CLAUDE.md` | Project memory & conventions | Updated to `TarsChatbotStudioDb`, `.env` secrets, Stored Procedures (`dbo.usp_*`), and Data Protection stability (`SetApplicationName("SupportAgent")`). |
| `README.md` | Studio onboarding & quickstart | Updated for Clean Architecture (`Tars.Domain`..`Tars.Api`), `TarsChatbotStudioDb`, `deploy-procedures.sql`, `.env` setup, 6 studio routes, monolith logo, and `dotnet test` / `npm run build` / `npm test`. |
| `TARS_PROJECT_DOCUMENTATION.md` | Authoritative project & change reference | This document — updated for Clean Architecture layers, `TarsChatbotStudioDb`, `.env`, monolith robot logo, 4-file Angular components, and Stored Procedures. |
| `AGENT_TICKET_TRACKER_DOCS.md` | Legacy ticket-tracker documentation | Prior 1,264-line reference snapshot from the retired HRMS Ticket Tracker era (`Teams`, `SupportTickets`, Playwright, Email). Preserved for historical reference only. |
| `TOKEN_AND_VECTOR_AUDIT.md` | Gemini token & RAG scaling audit | Pre-Qdrant analysis of token billing across Gemini calls and vector scan bottlenecks. |

---

### 7.2 `.claude/` Tooling, Hooks, Rules, Skills & Subagents (17 files)

| File | Role | Key Details & Relationships |
|---|---|---|
| `.claude/launch.json` | Local dev server launcher config | Defines `tars-api` (`dotnet run --project backend/Tars.Api`, `:5055`) and `tars-ui` (`npx ng serve --port 4200` in `frontend/tars-ui`, `:4200`). |
| `.claude/settings.json` | Claude Code hooks & MCP wiring | Binds PreToolUse (`guard-generated.mjs`, `guard-bash.mjs`), PostToolUse (`validate-edited.mjs`), and enables `tars-sql` from `.mcp.json`. |
| `.claude/agents/code-reviewer.md` | Read-only Sonnet code review agent | Audits diff correctness, state transitions, API contracts (`API.md` ↔ `Controllers` ↔ `api.service.ts`), Dapper parameterization, null handling, and doc sync. |
| `.claude/agents/security-reviewer.md` | Read-only Opus security review agent | Audits secret hygiene, DPAPI key/token storage, read-only guards, HMAC signature checks, file upload validation, SQLi/XSS/prompt injection guards, and `tars-sql` safety. |
| `.claude/agents/ui-reviewer.md` | Read-only Sonnet UI review agent | Audits CSS tokens, light/dark parity, single-scrollbar layout, `td.fill` truncation, button hierarchy, Angular template whitespace/class collisions, empty/skeleton/error states, and accessibility. |
| `.claude/hooks/guard-bash.mjs` | Pre-execution shell guardrail | Blocks destructive filesystem deletes, SQL `DROP`/`TRUNCATE`/`DELETE` without `WHERE`, `git reset --hard`/`clean -f`/`push --force`, `dotnet user-secrets list/clear`, exfiltration of `appsettings.json`, and `sqlcmd` without `MSSQLSERVER01`. |
| `.claude/hooks/guard-generated.mjs` | Pre-edit path protection hook | Blocks edits to `node_modules/`, `package-lock.json`, `frontend/*/(dist|.angular)/`, and `backend/*/(bin|obj|keys|auth|wwwroot/screenshots)/`. |
| `.claude/hooks/validate-edited.mjs` | Post-edit static validator | Validates JSON syntax, rejects raw hex/`rgb()`/`Inter` in `frontend/*/src/app/**/*`, scans for typed secrets, and runs `node --check` on `.js/.mjs/.cjs`. |
| `.claude/rules/01-workflow.md` | Process rulebook | Enforces SDD specs first, multi-file plans before execution, clarifying questions, small verifiable steps, honest reporting, and changelog/decision updates. |
| `.claude/rules/02-guardrails.md` | Safety & integrity rules | Secret hygiene, DB target (`localhost\MSSQLSERVER01`/`SupportAgentDb`), read-only invariants, mandatory build+browser verification, no unapproved dependencies, and prompt-injection isolation. |
| `.claude/rules/03-frontend-style.md` | Scoped frontend conventions | Applies to `frontend/**/*.{ts,html,scss}`: CSS tokens only in `styles.scss`, `btn-primary` hierarchy, light+dark themes, `.content` single scroll container, `td.fill`, Angular whitespace & global utility class rules, `OnPush`/signals/`ApiService`. |
| `.claude/rules/04-backend-style.md` | Scoped backend conventions | Applies to `backend/**/*.{cs,csproj}`: thin controllers, Dapper repositories in `Data/`, typed `Options`, `GeminiClientService` gateway, `ApiError` responses, `SupportAgent` protector stability, and `Services/Brd/` purity. *(Note: still cites retired `TicketWorkflowService`.)* |
| `.claude/rules/05-database.md` | Scoped database rules | Applies to `{database/**,backend/**/Data/**}`: idempotent `schema.sql`, zero seed data, `DENY SELECT` on secret columns in `mcp-reader.sql`, `MSSQLSERVER01`. *(Note: still cites retired ticket columns as examples.)* |
| `.claude/skills/tars-api-endpoint/SKILL.md` | Skill: add/change API endpoint | Step-by-step recipe: `docs/sdd/API.md` → Controller/Service/Repo/DTO → `dotnet build` → Swagger & `tars-sql` verify → `api.service.ts`/`models.ts` → `npm run build`. |
| `.claude/skills/tars-feature/SKILL.md` | Skill: SDD full feature delivery | Explicit-invocation checklist: `docs/sdd/specs/<slug>.md` → approval → `API.md`/`PLAN.md`/`SPEC.md` → plan, build, verify, update logs, review agents. |
| `.claude/skills/tars-ticket-debug/SKILL.md` | Legacy skill: ticket triage diagnostics | Checklist referencing retired `tars_ticket`, `VerificationRuns`, and `logs/emails/` from the ticket-tracker era. |
| `.claude/skills/tars-ui-check/SKILL.md` | Skill: browser glitch audit | Checklist testing all routes × desktop `1366px`/mobile `375px` × light/dark themes, JS overflow checks, scrollbar audit, truncation, and interactive drawer/modal checks. |

---

### 7.3 Backend Clean Architecture (`backend/Tars.sln` — 5 Projects)

`backend/Tars.sln` separates dependencies strictly along Clean Architecture boundaries:

| Project | File Count | Dependencies & Responsibilities |
|---|---|---|
| **`backend/Tars.Domain/`** | 17 files | Zero external NuGet/project dependencies. Houses `Entities/` (`AiProviderSetting`, `ApiUsageLog`, `BrdUpload`, `ChatMessage`, `ChatSession`, `ModuleDocChunk`, `ModuleDocImage`, `ModuleDocumentFile`, `Project`, `ProjectModule`), `Catalog/` (`ModelCatalog`, `KnowledgeIntents`), `Enums/` (`TokenCheckStatus`), `Exceptions/` (`DomainException`, `NotFoundException`, `ConflictException`, `ValidationException`, `UnauthorizedApiKeyException`, `BrdReadException`), and `Common/` (`TextNormalizer`, `VectorMath`). |
| **`backend/Tars.Application/`** | 42 files | Depends only on `Tars.Domain` (+ `Microsoft.Extensions.DependencyInjection.Abstractions` / `Options` / `Logging.Abstractions`). Houses `DTOs/{Projects,Documents,Chat,Settings,Usage,Vector,Dashboard}/`, `Interfaces/Repositories/` (`IAiSettingsRepository`, `IBrdUploadRepository`, `IChatHistoryRepository`, `IDashboardRepository`, `IDocumentFileRepository`, `IDocumentImageRepository`, `IModuleRepository`, `IProjectRepository`, `IUsageRepository`), `Interfaces/Services/` (12 interfaces), `Options/Options.cs`, `Common/` (`DocumentHelper`, `JsonDefaults`), pure application `Services/` (`ChatRagService`, `RagDocumentService`, `DocumentMatcher`, `IntentRules`, `ModuleNameMatcher`, `QuerySpelling`, `GuideJsonPeek`, `ProjectSearchMetaCache`, `UsageTrackingService`), and `DependencyInjection.AddApplication()`. |
| **`backend/Tars.Infrastructure/`** | 33 files | Depends on `Tars.Application` & `Tars.Domain` (`Dapper`, `Microsoft.Data.SqlClient`, `PdfPig`, `DocumentFormat.OpenXml`, ASP.NET Core Data Protection, Hosting/Http). Houses `Configuration/DotEnvLoader.cs`, `Persistence/` (`DbConnectionFactory`, `TvpParameters`, and 9 repositories executing `dbo.usp_*` via `CommandType.StoredProcedure` exclusively), `Security/` (`AiSettingsService`, `QdrantSettingsService`, `ProjectKeyService`, `DocumentLinkService`), `External/Gemini/GeminiClientService.cs`, `External/Qdrant/` (`QdrantVectorService`, `QdrantSyncService`, `QdrantStartupService`), `DocumentProcessing/Brd/` (12 parser/OCR/chunking/image helpers), and `DependencyInjection.AddInfrastructure()`. |
| **`backend/Tars.Api/`** | 14 files | Thin presentation & composition root (`Program.cs`, sanitized `appsettings.json`, `Properties/launchSettings.json`, `Middleware/ExceptionHandlingMiddleware.cs`, and 9 thin `Controllers/*` returning domain/application DTOs and `ApiError`). |
| **`backend/Tars.Api.Tests/`** | 12 files | Deterministic xUnit suite (`113` tests): `DocumentImageExtractionTests`, `DocumentLinkTests`, `DocumentRequestTests`, `GuideJsonPeekTests`, `IntentRulesTests`, `ModuleNameMatcherTests`, `MultiTurnConversationTests`, `PdfReaderTests`, `PlatformStudioTests`, `QdrantVectorServiceTests`, and `CleanArchitectureAndEnvTests` (layer isolation + `.env` parsing). |

---

### 7.4 Backend Controllers (`backend/Tars.Api/Controllers/` — 9 files)

| File | Role | Endpoints / Symbols & Responsibilities |
|---|---|---|
| `backend/Tars.Api/Controllers/ApiControllerBase.cs` | Shared API controller helpers | Record `ApiError(string Error)`, helpers `Fail`, `BadRequestError` (`400`), `NotFoundError` (`404`), `ConflictError` (`409`), and string trimmer `Clean`. |
| `backend/Tars.Api/Controllers/AiSettingsController.cs` | AI provider settings & key check | `GET /api/settings/ai`, `PUT /api/settings/ai`, `POST /api/settings/ai/validate` delegating to `AiSettingsService`. |
| `backend/Tars.Api/Controllers/ChatHistoryController.cs` | Saved chat sessions & replay | `GET /api/chat-history` (paginated search/project/source filter), `GET /{sessionId}` (re-signs image/doc links via `ChatRagService.GetSessionDetailAsync`), `PATCH /{sessionId}` (rename), `DELETE /{sessionId}`, `DELETE` (bulk clear). |
| `backend/Tars.Api/Controllers/DashboardController.cs` | Studio Command Center summary | `GET /api/dashboard/summary` — runs `DashboardRepository`, `AiSettingsService`, `UsageTrackingService`, and read-only `QdrantVectorService.GetReadOnlyStatusAsync` in parallel to compute `DashboardSummaryDto`. |
| `backend/Tars.Api/Controllers/DocumentsController.cs` | Project-level document management | `GetDocuments`, `UploadDocument` (≤30 MB), `UploadDocumentsBatch` (`1–50` files, ≤30 MB each, ≤1.5 GB total), `RemoveDocument` (`DELETE ?fileName=`), `GetChunks`, `GetImages` (30-min signed URLs), `GetUploads` (`/uploads` & `/brd-uploads`), `ReindexDocuments` (`POST ?fileName=`). Automatically resolves/creates the project's default `'Project Knowledge'` container via `GetOrCreateDefaultModuleIdAsync`. |
| `backend/Tars.Api/Controllers/ProjectChatbotController.cs` | Public authenticated Chatbot API | `POST /api/v1/projects/{projectCode}/chat`, `POST /api/v1/projects/{projectCode}/chat/stream` (SSE `status`, `delta`, `step`, `images`, `sources`, `reset`, `done`, `error`), `GET /health`, `GET /api/v1/documents/{token}` (15-min inline binary), `GET /api/v1/doc-images/{token}` (30-min image). Authorizes `X-Project-Api-Key` / `Bearer` / `X-Tars-Playground: 1`. |
| `backend/Tars.Api/Controllers/ProjectsController.cs` | Projects & API key lifecycle | `GetAll`, `Get`, `Create` (returns plaintext `tars_pk_...`), `Update`, `GetApiKey` (DPAPI-decrypted), `RotateApiKey`, `Delete` (cascades SQL + invalidates cache + deletes Qdrant points), `SyncToVectorStore` (`POST /{id}/vector/sync`). |
| `backend/Tars.Api/Controllers/UsageController.cs` | Token & quota telemetry | `GET /api/usage/summary?projectId=&days=7` (`1–90` days clamped) via `UsageTrackingService`. |
| `backend/Tars.Api/Controllers/VectorController.cs` | Qdrant Cloud settings, probe & sync | `GET/PUT /api/vector/settings`, `POST /api/vector/settings/validate`, `GET/POST /api/vector/verify` (strictly read-only `GET /collections`), `POST /api/vector/sync` (cluster-wide backfill). |

---

### 7.5 Backend Persistence Layer (`backend/Tars.Infrastructure/Persistence/` — 12 files, Stored Procedures Only)

Every repository implements its `Tars.Application/Interfaces/Repositories/I*Repository` interface and invokes SQL Server Stored Procedures via Dapper with `commandType: CommandType.StoredProcedure` (zero inline T-SQL anywhere in C#):

| File | Role | Stored Procedures & TVPs Invoked |
|---|---|---|
| `DbConnectionFactory.cs` | Connection creation & async open helper | `IDbConnectionFactory.Create()` (`SqlConnection` using `.env` `CONNECTION_STRING` / `ConnectionStrings:DefaultConnection`), `DbExtensions.OpenAsync()`. |
| `TvpParameters.cs` | Table-Valued Parameter builders | Builds `dbo.IntIdList`, `dbo.ChunkInsertTableType`, and `dbo.DocImageInsertTableType` parameters (passing `null` safely on empty sequences per `SqlClient` TVP rules). |
| `AiSettingsRepository.cs` | AI/Qdrant settings store (`dbo.AiProviderSettings`) | `usp_AiSettings_GetByProvider`, `usp_AiSettings_Upsert`, `usp_AiSettings_UpdateValidation`. |
| `BrdUploadRepository.cs` | Audit log for document uploads (`dbo.BrdUploads`) | `usp_BrdUploads_AddIndexed`, `usp_BrdUploads_AddFailed`, `usp_BrdUploads_ListByProject`. |
| `ChatHistoryRepository.cs` | Conversation & turn persistence | `usp_ChatSessions_Get`, `usp_ChatMessages_GetBySession`, `usp_ChatHistory_SaveExchange`, `usp_ChatSessions_ListPaged`, `usp_ChatSessions_GetSummary`, `usp_ChatSessions_Rename`, `usp_ChatSessions_Delete`, `usp_ChatSessions_Clear`. |
| `DashboardRepository.cs` | Aggregate studio counts | `usp_Dashboard_GetCounts`. |
| `DocumentFileRepository.cs` | Raw document binary store (`dbo.ModuleDocumentFiles`) | `usp_DocumentFiles_Save`, `usp_DocumentFiles_Get`, `usp_DocumentFiles_ListByModule`, `usp_DocumentFiles_ListByProject` + `ContentTypeFor`. |
| `DocumentImageRepository.cs` | Extracted visual figure store (`dbo.ModuleDocImages`) | `usp_DocumentImages_Replace`, `usp_DocumentImages_DeleteByDocument`, `usp_DocumentImages_GetMetaByIds`, `usp_DocumentImages_GetMetaBySectionFamily`, `usp_DocumentImages_GetByModule`, `usp_DocumentImages_GetByProject`, `usp_DocumentImages_GetBinary`. |
| `ModuleRepository.cs` | Modules/containers, chunks & Qdrant hydration | `usp_Modules_{Create,GetById,GetByProject,Update,Delete,GetOrCreateDefault}`, `usp_Documents_{FindModuleIds,GetMatchingNames,List,RemoveByProject,RemoveByModule,ReplaceChunks}`, `usp_Chunks_{GetByIds,GetBySectionFamily,GetProjectFiltered,GetProjectSearchMeta,GetModuleVocabulary,GetByModule,GetProjectChunks,GetAllForBackfill}`. |
| `ProjectRepository.cs` | Projects CRUD & secure projection | `usp_Projects_List`, `usp_Projects_GetById`, `usp_Projects_GetDtoById`, `usp_Projects_GetByCode`, `usp_Projects_Create`, `usp_Projects_Update`, `usp_Projects_UpdateApiKey`, `usp_Projects_Delete`. |
| `UsageRepository.cs` | API usage telemetry (`dbo.ApiUsageLogs`) | `usp_Usage_Log`, `usp_Usage_GetModelWindows`, `usp_Usage_GetWindowTotals`, `usp_Usage_GetDailySeries`, `usp_Usage_GetByProject`. |

---

### 7.6 Backend Models, Catalog & Options (`backend/Tars.Api/Models/` — 4 files)

| File | Role | Key Types & Constants |
|---|---|---|
| `backend/Tars.Api/Models/Options.cs` | Strongly-typed `IOptions<T>` configs | `GeminiOptions` (`MockGemini`, `EmbeddingModel`, `EmbeddingDimensions`, `DefaultModel`, `FallbackModels`, `OcrModel`, OCR caps), `KnowledgeOptions` (`TopK=8`, `MinScore=0.55`, `MinScoreMock=0.12`, `RateLimitPerMinute=30`, `AnswerTimeoutSeconds=30`, refusal messages), `AppOptions`, `QdrantOptions` (with `Resolve(IConfiguration?)`). |
| `backend/Tars.Api/Models/ModelCatalog.cs` | AI model catalog, quota tiers & modes | `ModelTierLimits`, `ModelDefinition`, `AnalysisModeProfile`, `AnalysisModes` (`Fast`, `Balanced`, `Deep`, `StrictVisual`), `QuotaTiers` (`Free`, `Paid`, `Custom`), `ModelCatalog.BuiltIn` (7 models + `LimitsFor`, `DisplayNameFor`, `ModeForModel`). |
| `backend/Tars.Api/Models/Entities.cs` | SQL entity classes | `AiProviderSetting` (`[JsonIgnore] ApiKeyEnc`), `Project` (`[JsonIgnore] ProjectApiKeyHash`, `[JsonIgnore] ProjectApiKeyEnc`), `ProjectModule` (`Documents`), `ModuleDocChunk` (`DocumentName`, `ImageIdsJson`), `ChatSession`, `ChatMessage`, `ApiUsageLog`. |
| `backend/Tars.Api/Models/Dtos.cs` | API/DTO contracts & projections | `JsonDefaults.Web`; Project & Key DTOs (`ProjectUpsertDto`, `ProjectDto`, `ProjectCreatedDto`, `ProjectApiKeyDto`); Document/Chunk/Image/Batch DTOs (`BrdUploadResultDto`, `BatchBrdUploadResultDto`, `ReindexDocumentsResultDto`); AI Settings & Usage DTOs (`AiSettingsDto`, `UsageSummaryDto`, `ModelQuotaStatusDto`); Dashboard & Vector DTOs (`DashboardSummaryDto`, `VectorSettingsDto`, `VectorVerifyResultDto`, `VectorSyncResultDto`); Chatbot & History DTOs (`ChatRequestDto`, `ChatResponseDto`, `ProjectHealthDto`, `ChatStreamEvent`, `KnowledgeIntents`, `ChatSessionSummaryDto`, `ChatSessionDetailDto`, `StoredChatImageRef`, `StoredChatDocRef`); Retrieval Projections (`ProjectChunk`, `ProjectSearchMetaRow`, `ModuleVocabRow`, `BackfillChunkRow`). |

---

### 7.7 Backend Core Services (`backend/Tars.Api/Services/` — 16 files)

| File | Role | Key Mechanics & Interactions |
|---|---|---|
| `backend/Tars.Api/Services/AiSettingsService.cs` | Runtime AI settings & live key validation | Caches `AiRuntimeConfig`, DPAPI-protects Gemini keys (`"SupportAgent.AiProviderKey.v1"`), falls back to `GeminiOptions`, probes `GET /v1beta/models?pageSize=100`, discovers live models, merges `ModelCatalog.BuiltIn` + live models into `AiSettingsDto`. |
| `backend/Tars.Api/Services/ChatRagService.cs` | Core Zero-Hallucination Chatbot RAG & History engine | Orchestrates `AskAsync` (streaming & non-streaming), mode-aware strictness gating, multi-turn `ConversationAnchor` (with single-container `"Project Knowledge"` doc scoping), parallel Qdrant retrieval + SQL fallback, `IntentRules` & `DocumentMatcher` overrides, `WithSectionFamilyAsync` + `ShouldExpandDocument`, `BuildAnswerImages` fallback, `ChatHistoryRepository` persistence, and `GetSessionDetailAsync` URL re-signing. |
| `backend/Tars.Api/Services/DocumentLinkService.cs` | Signed URL token minter/verifier | Domain-separated SHA-256 keys from `App:HmacSecret`: document links (`"tars.document-link.v1\|"`, 15 min → `/api/v1/documents/{token}`) and extracted image links (`"tars.doc-image.v1\|"`, 30 min → `/api/v1/doc-images/{token}`). |
| `backend/Tars.Api/Services/DocumentMatcher.cs` | Explicit document request resolver | Regex `LooksLikeDocumentRequest`, `RequestedType` (`brd\|prd\|sop`), `TopicTerms` (5-char prefix stems), `Match(message, docs, context, anchoredModuleId?, anchoredDocuments?)` scoring exact/anchored/ambiguity ties. |
| `backend/Tars.Api/Services/GeminiClientService.cs` | Gemini REST client & 4 AI operations | Executes `EmbedDocumentsAsync`, `EmbedQueryAsync`/`EmbedQueriesAsync`, `OcrPdfPagesAsync`, and `AnswerFromDocumentsAsync` (`GenerateJsonAsync` + `StreamJsonAsync` with `GuideJsonPeek`); logs usage to `UsageTrackingService`; marks `PerDay` 429s into 15-min cooldowns; implements deterministic `MockEmbed` (256-d FNV-1a stem vector) & `Cosine`. |
| `backend/Tars.Api/Services/GuideJsonPeek.cs` | Incremental SSE JSON scanner | `Read(string partial)` extracts partial `intent`, `inScope`, streaming `answer` text (dropping cut escapes), and closed `steps[]` items during Gemini SSE streaming. |
| `backend/Tars.Api/Services/IntentRules.cs` | Deterministic action-intent guard | Regexes `LooksLikeActionRequest` (excluding document requests) and `LooksLikeActionStatus` so the assistant never pretends it performs live application actions. |
| `backend/Tars.Api/Services/ModuleNameMatcher.cs` | Fuzzy module name resolver from prose | `NamedIn(text, modules)` filters generic nouns and shared module tokens, matches plural-trimmed or distance-≤1 (`≥5` chars) distinctive words, returns `null` on ties. |
| `backend/Tars.Api/Services/ProjectKeyService.cs` | Per-project API key generator & DPAPI protector | Generates `tars_pk_` keys (24 random bytes base64url), SHA-256 hashes + constant-time `VerifyHash`, and DPAPI-encrypts (`"SupportAgent.ProjectApiKey.v1"`) for owner copy. |
| `backend/Tars.Api/Services/ProjectSearchMetaCache.cs` | Thread-safe in-memory search metadata cache | Caches `QuerySpelling` vocabularies, document lists, `ModuleTitleTerms`, and `TitleBonusFor` IDF maps per project & module with optimistic version counters—invalidated on project/module/doc updates. |
| `backend/Tars.Api/Services/QdrantSettingsService.cs` | Qdrant Cloud config & DPAPI token manager | Encrypts Qdrant Cloud keys (`"SupportAgent.QdrantApiKey.v1"`), validates HTTPS or loopback URLs, resolves precedence (`Candidate` → `UiDpapi` → `UserSecrets` → `Environment` → `Configuration`), and records validation timestamps. |
| `backend/Tars.Api/Services/QdrantSyncService.cs` | Batch Qdrant backfill & project re-sync | Streams SQL chunks via `GetAllChunksForBackfillAsync(100)` (`SyncAllAsync`, `SyncProjectAsync`), embeds via `GeminiClientService`, computes `MockEmbed`, and upserts points + `ImageIds`. |
| `backend/Tars.Api/Services/QdrantVectorService.cs` | Qdrant Cloud HTTP REST client | Manages `tars_brd_chunks` collection (`gemini` 768-d + `mock` 256-d Cosine vectors) and 4 payload indexes (`project_id`, `module_id`, `document_name`, `has_gemini`); implements read-only `VerifyConnectivityAsync` & `GetReadOnlyStatusAsync`, `UpsertPointsAsync`, `QueryAsync`, `DeleteBy*`, `UpdateModuleNameAsync`, `CountAsync`, `GetDocumentGeminiVectorsAsync`, and `DescribeFailure` with secret redaction. |
| `backend/Tars.Api/Services/QuerySpelling.cs` | Domain-scoped typo corrector | Builds per-project/module vocabulary (`≥3` chars + hyphenated compounds) and corrects query words (`≥5` chars) within Optimal-String-Alignment distance (`≤1` for len ≤8, `≤2` above, `≤1` for compound matches). |
| `backend/Tars.Api/Services/RagDocumentService.cs` | BRD indexing & module retrieval | `IndexAsync` runs `BrdDocumentReader` → `BrdChunker` → reuses unchanged Qdrant Gemini vectors → embeds fresh chunks → saves `ModuleDocImages` + `ModuleDocChunks` in locked transaction → saves `ModuleDocumentFiles` → invalidates cache → syncs Qdrant. |
| `backend/Tars.Api/Services/UsageTrackingService.cs` | Token telemetry, rate limits & cooldowns | Concurrent `Cooldowns` map, `ExtractUsageMetadata`, `RecordAsync` to `UsageRepository`, and `GetSummaryAsync` computing remaining RPD/RPM/TPM per model. |

---

### 7.8 Backend BRD Parsing, OCR, Image Extraction & Chunking Engine (`backend/Tars.Api/Services/Brd/` — 12 files)

| File | Role | Key Components & Logic |
|---|---|---|
| `backend/Tars.Api/Services/Brd/BrdModel.cs` | Shared BRD domain records & image helpers | Records `BrdImage`, `BrdBlock`, `BrdChunk`, `BrdReadResult`, `BrdReadException`; internal `BrdImageHelpers` (PDF min `140×100` px, min `4096` B, watermark threshold `≥3` pages, PNG IHDR / JPEG SOF header dimension reader, `CaptionPattern`). |
| `backend/Tars.Api/Services/Brd/BrdFileType.cs` | Extension & magic-byte validator | Validates `.pdf` (`%PDF-`), `.docx` (`PK\x03\x04`), `.md`/`.txt` (UTF-16 BOM or NUL-free UTF-8). |
| `backend/Tars.Api/Services/Brd/BrdDocumentReader.cs` | Ingestion & OCR orchestrator | Routes upload to PDF/DOCX/plain-text readers; enforces `MaxOcrPagesPerUpload` (40); batches OCR mini-PDFs (`OcrPagesPerRequest=4`, passes `projectId` for usage telemetry, splits halves if `>15 MB`, retries page-by-page); runs `SectionPath` + `BuildBlocks` pairing extracted images with blocks/captions. |
| `backend/Tars.Api/Services/Brd/BrdChunker.cs` | Section-scoped sliding-window chunker | Merges same-section `BrdBlock`s (`DefaultTargetChars=800`, `DefaultOverlapChars=120`), uses `TextBoundaries`, assigns `StartPage`/`EndPage`, links `ImageIndexes` by offset overlap/page span, and appends `[Visual: caption]`. |
| `backend/Tars.Api/Services/Brd/DocxBrdReader.cs` | OpenXML Word `.docx` parser | Extracts heading hierarchy (`heading`/`title` styles + outline levels), page breaks, non-duplicated textbox text (`OwnRuns`), tables (`Table: h1 \| h2` & `h1: v1 · ...`), embedded PNG/JPEG `A.Blip` images, filters repeated `≥3`-page logos, pairs captions. |
| `backend/Tars.Api/Services/Brd/PdfBrdReader.cs` | PdfPig layout, table, heading & image extractor | Groups words by baseline tolerance (`SameLine`), splits multi-column lines, strips `RepeatedEdgeLines` headers/footers, merges wrapped table cells (`MergeWrappedTableRows`), detects headings, extracts & deduplicates PDF XObject PNG/JPEG images, builds OCR mini-PDFs (`ExtractPages`). |
| `backend/Tars.Api/Services/Brd/PlainTextBrdReader.cs` | Strict Markdown & plain-text reader | Decodes strict UTF-8 / UTF-16 BOM, splits `\f` pages, strips MD table separators & inline formatting, detects headings. |
| `backend/Tars.Api/Services/Brd/HeadingDetector.cs` | Plain-text heading & furniture classifier | Recognizes Markdown `#`, multi-level numbering, `Section`/`Chapter`/`Annexure`, ALL-CAPS (`≤8` words, never table rows or sentences), and `IsPageFurniture`. |
| `backend/Tars.Api/Services/Brd/SectionPath.cs` | Hierarchical section breadcrumb tracker | Tracks numbered/top-level parent headings and produces `"TopLevel › Child"` section titles. |
| `backend/Tars.Api/Services/Brd/TextBoundaries.cs` | Grapheme- & sentence-safe splitter | `FindBreak` priority: `\n\n` > sentence enders (incl. Indic `।॥`, CJK `。`, Arabic `؟۔`) > `\n` > whitespace > UAX #29 grapheme cluster; `NextChunkStart`. |
| `backend/Tars.Api/Services/Brd/TextNormalizer.cs` | Canonical Unicode NFC cleaner | Normalizes text to `FormC` preserving ZWNJ/ZWJ, cleans newlines & whitespace. |
| `backend/Tars.Api/Services/Brd/TextQualityAnalyzer.cs` | PDF text-layer reliability scorer | Flags `Blank`, `ImageOnly`, and `Garbled` pages (`>2%` `U+FFFD`/PUA/control, legacy non-Unicode Indic fonts `Bijoy`/`Kruti`/`DevLys`/`Chanakya`/`Walkman`/`Shusha`/`*MJ`, or detached Indic vowel marks). |

---

### 7.9 Backend Background Workers (`backend/Tars.Api/Workers/` — 1 file)

| File | Role | Execution & Lifecycle Behavior |
|---|---|---|
| `backend/Tars.Api/Workers/QdrantStartupService.cs` | Startup Qdrant read-only connectivity check | On host boot, loads `QdrantSettingsService`, skips if disabled, else calls strictly read-only `QdrantVectorService.VerifyConnectivityAsync` (`GET /collections`) and logs status without creating collections or mutating data. |

---

### 7.10 Backend xUnit Test Suite (`backend/Tars.Api.Tests/` — 11 files)

Deterministic unit tests verifying parsing, matching, security signatures, streaming JSON recovery, conversation anchoring, Qdrant REST/settings contracts, and Studio services (`dotnet test backend\Tars.Api.Tests --artifacts-path <temp dir>`).

| File | Coverage Area |
|---|---|
| `backend/Tars.Api.Tests/Tars.Api.Tests.csproj` | Test project (`net10.0`, `xunit 2.9.3`, `xunit.runner.visualstudio 3.1.4`, `Microsoft.NET.Test.Sdk 17.14.1`, refs `Tars.Api`). |
| `backend/Tars.Api.Tests/DocumentImageExtractionTests.cs` | Synthetic PNG/JPEG/PDF/DOCX extraction, small-icon & repeated-watermark filtering, `BrdChunker` visual markers, `GeminiClientService.ParseGuideAnswer` image indices, `ChatRagService.BuildAnswerImages` fallback & module boundary guard (`/api/v1/doc-images/`). |
| `backend/Tars.Api.Tests/DocumentLinkTests.cs` | `DocumentLinkService` document & image signed URL creation (`/api/v1/documents/`, `/api/v1/doc-images/`), expiry (`410` semantics), signature tampering, cross-token domain isolation, wrong-secret checks. |
| `backend/Tars.Api.Tests/DocumentRequestTests.cs` | `DocumentMatcher.LooksLikeDocumentRequest`, `RequestedType`, and single vs tied `Match` outcomes. |
| `backend/Tars.Api.Tests/GuideJsonPeekTests.cs` | Character-by-character incremental JSON extraction of `intent`, `inScope`, partial `answer`, escapes, `steps[]`, and Markdown fences. |
| `backend/Tars.Api.Tests/IntentRulesTests.cs` | `IntentRules.LooksLikeActionRequest` & `LooksLikeActionStatus` positive/negative classification cases. |
| `backend/Tars.Api.Tests/ModuleNameMatcherTests.cs` | Deterministic module identification, generic-word filtering, 1-typo tolerance, and tie rejection. |
| `backend/Tars.Api.Tests/MultiTurnConversationTests.cs` | Multi-turn `ConversationAnchor` across 4+ turns, filler/out-of-scope filtering, strict score gate, topic switch, contextual SOP requests, stubbed Qdrant parallel module/anchored-doc querying, `StitchSectionFamily`, and `"Project Knowledge"` container-module doc anchoring + compound normalization (`offrole` → `off-role`). |
| `backend/Tars.Api.Tests/PdfReaderTests.cs` | `PdfBrdReader` wrapped table row merging, bold-lede/column false-positive heading guards, and `SectionPath`. |
| `backend/Tars.Api.Tests/PlatformStudioTests.cs` | `ProjectKeyService` key generation/hashing/DPAPI round-trip, `UsageTrackingService` `usageMetadata` parsing & rate-limit cooldowns, `ModelCatalog` + `AnalysisModes` tier limits, and `DocumentsController` 50-file / 1.5 GB batch enforcement. |
| `backend/Tars.Api.Tests/QdrantVectorServiceTests.cs` | Stubbed `HttpMessageHandler` tests for read-only `VerifyConnectivityAsync` (error classification + token redaction), `GetReadOnlyStatusAsync`, collection/index creation (`gemini` + `mock` + 4 indexes), 100-point upsert batching, filtered vector query, delete variants, `GetDocumentGeminiVectorsAsync` scroll, and `QdrantSettingsService` HTTPS/loopback + token precedence. |

---

### 7.11 Database Scripts & MCP Tools (`database/` — 13 files & `tools/mcp/tars-sql/` — 4 files)

| File | Role | Key Details |
|---|---|---|
| `database/schema.sql` | Pure idempotent SQL Server DDL | Creates `TarsChatbotStudioDb` + all **10 active tables**, upgrade columns, data hygiene updates, and 9 explicit indexes. Contains zero seed data. |
| `database/deploy-procedures.sql` | Master Stored Procedure deployer | Idempotent script running `sp_Types.sql` + all 9 domain stored procedure scripts via `:r` SQLCMD includes (`3` table types + `59` `dbo.usp_*` procedures). |
| `database/stored-procedures/*.sql` | Structured Stored Procedures (10 files) | `sp_Types.sql`, `sp_AiSettings.sql`, `sp_Projects.sql`, `sp_ModulesAndChunks.sql`, `sp_DocumentFiles.sql`, `sp_DocumentImages.sql`, `sp_BrdUploads.sql`, `sp_ChatHistory.sql`, `sp_Usage.sql`, `sp_Dashboard.sql` — all idempotent `CREATE OR ALTER` with `SET NOCOUNT ON; SET XACT_ABORT ON;` and `TRY...CATCH` transactions for multi-table writes. |
| `database/mcp-reader.sql` | Read-only MCP database account setup | Targets `TarsChatbotStudioDb`; creates `tars_mcp_reader` (`WITHOUT LOGIN`), grants `db_datareader`, and executes `DENY SELECT` on `AiProviderSettings(ApiKeyEnc)` and `Projects(ProjectApiKeyEnc, ProjectApiKeyHash)`. |
| `tools/mcp/tars-sql/package.json` | Node MCP server manifest | `"tars-sql-mcp"`, Node `>=18`, deps `@modelcontextprotocol/sdk 1.32.2`, `zod 4.6.7`. |
| `tools/mcp/tars-sql/package-lock.json` | npm lockfile for `tars-sql-mcp` | Pins exact MCP SDK + Hono/Zod dependency graph. |
| `tools/mcp/tars-sql/Invoke-TarsSql.ps1` | Sandboxed PowerShell SQL query runner | Connects to `TarsChatbotStudioDb` (`localhost\SQLEXPRESS` / `MSSQLSERVER01`), Windows Auth, executes as `tars_mcp_reader` (`WITH NO REVERT`), returns JSON stdout. |
| `tools/mcp/tars-sql/server.mjs` | Read-only SQL MCP stdio server | Exposes **5 tools**: `tars_sql_info`, `tars_sql_list_tables`, `tars_sql_describe_table`, `tars_sql_query`, `tars_usage_stats`; scrubs credentials/JWTs via `maskSecrets`. |

---

### 7.12 Frontend Workspace, Config, Styles & Root Shell (`frontend/tars-ui/` root, `.vscode/`, `public/`, `src/` — 22 files)

| File | Role | Key Details |
|---|---|---|
| `frontend/tars-ui/.editorconfig` | Editor formatting baseline | 2-space indent, UTF-8, single quotes for `.ts`. |
| `frontend/tars-ui/.gitignore` | Angular-specific ignores | Excludes `dist/`, `.angular/cache`, `node_modules/`, preserves `.vscode/{settings,tasks,launch,extensions,mcp}.json`. |
| `frontend/tars-ui/.prettierrc` | Prettier config | `printWidth: 100`, `singleQuote: true`, `angular` HTML parser. |
| `frontend/tars-ui/README.md` | Frontend dev commands | `npm install`, `npm start` (`:4200`), `npm run build` (`dist/tars-ui`). |
| `frontend/tars-ui/package.json` | npm package manifest | `@angular/* ^22.3.0`, `rxjs ~7.8.0`, `typescript ~6.0.2`, `prettier ^3.8.1`, `vitest ^5.1.2`, `jsdom ^31.3.0`, `npm@11.16.0`. |
| `frontend/tars-ui/angular.json` | Angular CLI build/serve/test config | Builder `@angular/build:application` + `@angular/build:unit-test` (Vitest, `watch: false`), SCSS styles, `public/` assets, `src/styles.scss`, production budgets (`500kB`/`1MB` initial, `4kB`/`8kB` component style). |
| `frontend/tars-ui/tsconfig.json` | Base TypeScript config | Strict flags (`noImplicitOverride`, `noPropertyAccessFromIndexSignature`, `strictInjectionParameters`, `strictInputAccessModifiers`), `ES2022`. |
| `frontend/tars-ui/tsconfig.app.json` | App compilation config | Includes `src/**/*.ts`, excludes `**/*.spec.ts`. |
| `frontend/tars-ui/tsconfig.spec.json` | Unit test TypeScript config | Configures `vitest/globals` types for `src/**/*.spec.ts`. |
| `frontend/tars-ui/.vscode/extensions.json` | Recommended IDE extensions | Suggests `angular.ng-template`. |
| `frontend/tars-ui/.vscode/launch.json` | Chrome attach debug config | Configures `ng serve` (`:4200`) & `ng test` Chrome launch profiles. |
| `frontend/tars-ui/.vscode/tasks.json` | Background npm watch tasks | Defines background problem matchers for `npm: start` and `npm: test`. |
| `frontend/tars-ui/public/tars-logo.png` | Master monolith robot PNG | High-resolution `2048×2048` ARGB brand artwork. |
| `frontend/tars-ui/public/tars-logo-192.png` | Studio UI PNG mark | Tight-centered `192×192` RGBA PNG used in sidebar, onboarding, empty states, welcome screens, and touch icon. |
| `frontend/tars-ui/public/tars-logo-48.png` | Compact PNG brand mark | `48×48` RGBA PNG used in favicon, compact mobile topbar, and message badges. |
| `frontend/tars-ui/public/favicon.ico` | Browser favicon | Multi-resolution ICO (`16×16`, `32×32`, `48×48`) generated from the monolith logo. |
| `frontend/tars-ui/src/index.html` | SPA HTML shell | Sets title `"TARS · Multi-Project AI Chatbot API Studio"`, links `tars-logo-48.png` / `tars-logo-192.png` / `favicon.ico`, sets dark-first `data-theme="dark"` pre-boot from `tars.theme`, loads `DM Sans`, `JetBrains Mono`, and `Space Grotesk` fonts. |
| `frontend/tars-ui/src/main.ts` | Application bootstrap | Calls `bootstrapApplication(AppComponent, appConfig)`. |
| `frontend/tars-ui/src/styles.scss` | Global "Obsidian Core" Design System | Dark-first solid high-contrast surface tokens (`#06080D`, `#090B10`, `#11151E`, cyan `#22D3EE` + indigo `#6366F1` accents) + crisp Light Mode (`[data-theme='light']`), slim scrollbars, `.content` scroll container, tables, drawers, modals, `.terminal`, `.meter-track`/`.meter-fill`, chat bubbles, step lists, visual cards, toasts. |
| `frontend/tars-ui/src/app/app.config.ts` | Angular root providers | `provideBrowserGlobalErrorListeners()`, `provideHttpClient(withFetch(), withInterceptors([httpErrorInterceptor]))`, `provideRouter(routes, withComponentInputBinding(), withInMemoryScrolling({ scrollPositionRestoration: 'top' }))`. |
| `frontend/tars-ui/src/app/app.routes.ts` | Client router table | Shell (`ShellComponent`) routes `/dashboard` (default redirect + fallback `**`), `/projects`, `/knowledge`, `/playground`, `/playground/:projectCode`, `/history`, `/settings` (all lazy-loaded from `presentation/features/*`). |
| `frontend/tars-ui/src/app/app.component.{ts,html,scss,spec.ts}` | Root 4-file component | `AppComponent` (also aliased `App`), initializes `ThemeService` and mounts `<router-outlet />`, `<app-toast-stack />`, `<app-confirm-dialog />`. |

---

### 7.13 Frontend Clean Architecture: `core/`, `domain/`, `infrastructure/`

- **`frontend/tars-ui/src/app/core/`:**
  - `config/config.ts`: `API_BASE_URL` (`window.TARS_API_URL || window.ETHAN_API_URL || window.SUPPORT_AGENT_API_URL || 'http://localhost:5055'`).
  - `interceptors/http-error.interceptor.ts`: `ApiError`, `httpErrorInterceptor`, `errorMessage()`.
  - `services/`: `ConfirmService`, `LayoutService`, `PageService` (`usePage`), `SetupStatusService`, `ThemeService`, `ToastService`.
- **`frontend/tars-ui/src/app/domain/models/`:**
  - Feature-grouped TypeScript interfaces & types: `icon.model.ts` (`ICON_PATHS`, `IconName`), `ai-settings.model.ts`, `project.model.ts`, `document.model.ts`, `vector.model.ts`, `dashboard.model.ts`, `usage.model.ts`, `chat.model.ts`, re-exported via `index.ts`.
- **`frontend/tars-ui/src/app/infrastructure/api/`:**
  - `ApiClientService` (HTTP + progress upload helper) + focused domain clients (`DashboardApiService`, `SettingsApiService`, `UsageApiService`, `ProjectsApiService`, `VectorApiService`, `DocumentsApiService`, `ChatApiService`) unified behind `ApiService` facade.

---

### 7.14 Frontend Presentation Layer & Strict 4-File Components (`frontend/tars-ui/src/app/presentation/` — 24 + 1 Root = 25 Components, 100 Component Files + 1 Pipe)

Every component in `src/app/` follows the dedicated folder 4-file convention (`<name>.component.ts`, `<name>.component.html`, `<name>.component.scss`, `<name>.component.spec.ts`), using Obsidian Core CSS variables with zero raw hex/rgb or static inline styles:

- **Layout (`presentation/layout/`):** `shell/`, `sidebar/`, `topbar/`.
- **Shared Pipe (`presentation/shared/pipes/`):** `time-ago.pipe.ts` (`TimeAgoPipe`, `FullDatePipe`).
- **Shared Components (`presentation/shared/components/`):** `ai-onboarding-banner/`, `chat-message-card/`, `confirm-dialog/` (split from `modal`), `drawer/`, `empty-state/` (supports `[useBrandLogo]`), `http-badge/` (split from `status-badge`), `icon/`, `lightbox/`, `modal/`, `skeleton/`, `snippet-viewer/`, `status-badge/`, `toast-stack/`.
- **Feature Pages & Components (`presentation/features/`):**
  - `dashboard/dashboard-page/` (`/dashboard` Command Center)
  - `projects/projects-page/` (`/projects` Projects & APIs)
  - `knowledge/knowledge-page/`, `knowledge/brd-dropzone/`, `knowledge/brd-upload-history/` (`/knowledge` Knowledge Base)
  - `playground/playground-page/` (`/playground` & `/playground/:projectCode`)
  - `history/history-page/` (`/history` Chat History)
  - `settings/settings-page/` (`/settings` AI Settings & Usage)

---

### 7.16 Product Docs, SDD Specs, Prompts, Branding, Samples & Print PDF Pipeline (`docs/` — 48 files)

| Path | Role | Summary |
|---|---|---|
| **Architecture & Integration Docs (8 files)** |||
| `docs/CLAUDE-CODE-SETUP.md` | Claude Code & AI-DLC guide | Explains `.claude/` hooks, rules, skills, subagents, `tars-sql` MCP setup, and workflow philosophy. |
| `docs/DESIGN.md` | Legacy Sushi Design System guide | Documents original Sushi palette & layout rules *(frontend later evolved to "Obsidian Core" in `styles.scss`)*. |
| `docs/FLOW_AND_UX_PLAN.md` | Legacy UX & flow blueprint | Original HRMS ticket-tracker workflow, 6 AI touchpoints contract, email templates, and screen wireframes. |
| `docs/HRMS_REPORT_ISSUE_PROMPT.md` | Legacy host HRMS prompt | Prompt for embedding retired `hrms-integration-kit/` into a host HRMS app. |
| `docs/HRMS_PROCESS_GUIDE_PROMPT.md` | Legacy host HRMS widget prompt | Prompt for defaulting the retired HRMS widget to Help Assistant mode. |
| `docs/HRMS_MODAL_CONTEXT_PROMPT.md` | Legacy host HRMS context prompt | Prompt for retired dialog `contextProvider` & `Menu_url` wiring. |
| `docs/HRMS_JOURNEY_AND_STORAGE_PROMPT.md` | Legacy host HRMS journey prompt | Prompt for retired journey & storage snapshot capture. |
| `docs/HRMS_STREAMING_PROMPT.md` | Legacy host HRMS SSE prompt | Prompt for retired `/api/hrms/knowledge/ask/stream` consumption. |
| **Compiled Deliverable PDFs (2 binary files)** |||
| `docs/TARS-BRD.pdf` | Baseline Business Requirements PDF | Generated 12-page A4 PDF compiled from `docs/print/brd.html` (binary; legacy baseline). |
| `docs/TARS-PRD.pdf` | Baseline Product Requirements PDF | Generated 19-page A4 PDF compiled from `docs/print/prd.html` (binary; legacy baseline). |
| **AI-Driven Development Methodology (`docs/add/` — 2 files)** |||
| `docs/add/AI-DRIVEN-DEVELOPMENT.md` | Team AI-DLC playbook | Spec-driven + AI-driven loop and review checklists. |
| `docs/add/PROMPTS.md` | Reusable engineering prompt library | Templates for starting new features, bugfixes, UI glitch hunts, and SDD reviews. |
| **Brand Assets (`docs/brand/` — 5 files)** |||
| `docs/brand/tars-logo.png` | Master monolith robot PNG | High-resolution `2048×2048` ARGB source icon matching `frontend/tars-ui/public/tars-logo.png`. |
| `docs/brand/tars-logo-192.png` | Studio UI PNG mark | `192×192` tight-centered RGBA PNG logo. |
| `docs/brand/tars-logo-48.png` | Compact PNG brand mark | `48×48` tight-centered RGBA PNG logo. |
| `docs/brand/favicon.ico` | Multi-res favicon | Multi-resolution `16/32/48` ICO. |
| `docs/brand/tars-wordmark.svg` | Horizontal SVG wordmark lockup | Wordmark lockup. |
| **Print / PDF Toolchain & Screenshots (`docs/print/` — 10 files)** |||
| `docs/print/brd.html` | HTML/SVG source for `TARS-BRD.pdf` | 12-page A4 printable BRD *(legacy baseline)*. |
| `docs/print/prd.html` | HTML/SVG source for `TARS-PRD.pdf` | 19-page A4 printable PRD *(legacy baseline)*. |
| `docs/print/tars-print.css` | Print A4 stylesheet | Print styles adapted for `@page { size: A4; margin: 0; }`. |
| `docs/print/print.js` | Browser print pagination script | Supports `?p=N` preview, auto-computes `.total` & TOC page numbers, flags overflowing `.body` containers. |
| `docs/print/build.sh` | Headless Chrome PDF generator | Checks `data-overflow` and exports `docs/TARS-BRD.pdf` and `docs/TARS-PRD.pdf` via `--print-to-pdf`. |
| `docs/print/img/tars-logo.svg` | Copy of brand SVG for local HTML print | Same 64×64 SVG referenced by `brd.html` and `prd.html`. |
| `docs/print/img/detail.png` | Legacy UI screenshot (binary) | Ticket detail screen embedded in `TARS-PRD.pdf`. |
| `docs/print/img/integration.png` | Legacy UI screenshot (binary) | HRMS API & Kit screen embedded in `TARS-PRD.pdf`. |
| `docs/print/img/modules.png` | Legacy UI screenshot (binary) | Modules & BRDs screen embedded in `TARS-PRD.pdf`. |
| `docs/print/img/tickets.png` | Legacy UI screenshot (binary) | Support Tickets list screen embedded in `TARS-PRD.pdf`. |
| **Sample BRDs (`docs/samples/` — 3 files)** |||
| `docs/samples/sample-hrms-leave-brd.md` | Sample Markdown BRD | HRMS Leave Apply Module v1.2 (business rules BR-LA-01..08, validations, APIs). |
| `docs/samples/sample-hrms-leave-brd.docx` | Sample Word BRD (binary) | Generated `.docx` fixture for reader verification. |
| `docs/samples/sample-hrms-leave-brd.pdf` | Sample PDF BRD (binary) | Generated `.pdf` fixture with headers/footers and rule tables. |
| **Spec-Driven Development Core (`docs/sdd/` — 7 files)** |||
| `docs/sdd/README.md` | SDD index & workflow rules | Defines folder layout and spec → contract → code sequence. |
| `docs/sdd/SPEC.md` | Legacy product baseline specification | Baseline ticket-tracker behaviors & acceptance criteria. |
| `docs/sdd/PLAN.md` | Legacy architectural plan | Milestone tracking linking specs to pilot phases. |
| `docs/sdd/API.md` | **Updated** Studio API contract | Authoritative contract for `/api/v1/projects/{projectCode}/*`, `/api/dashboard/summary`, `/api/vector/*`, `/api/usage/summary`, `/api/settings/ai`, `/api/projects/*`, `/api/projects/{id}/documents*`, and `/api/chat-history/*`. |
| `docs/sdd/TASKS.md` | Legacy engineering task board | Pilot & Phase 3 backlog items prior to Studio pivot. |
| `docs/sdd/DECISIONS.md` | Architecture Decision Records (ADRs) | Chronological rationale for Dapper, DPAPI `SupportAgent` stability, BRD reader design, and styling tokens. |
| `docs/sdd/CHANGELOG.md` | Chronological change log | Detailed engineering changelog through the `2026-12-11` rename to TARS. |
| **Feature Specifications (`docs/sdd/specs/` — 14 files)** |||
| `docs/sdd/specs/_TEMPLATE.md` | Standard SDD spec template | Sections: Context, Behavior, Acceptance Criteria, Edge Cases, Files, Verification. |
| `docs/sdd/specs/assistant-intents-and-documents.md` | Intent routing & signed doc downloads | Specifies the 6 assistant intents, `execute_action` refusal, and 15-min signed original file downloads (`ModuleDocumentFiles`). |
| `docs/sdd/specs/assistant-streaming.md` | SSE live answer streaming | Specifies `/chat/stream` SSE event types (`status`, `delta`, `step`, `reset`, `done`, `error`), cancellation, and fallback. |
| `docs/sdd/specs/brd-reader.md` | Layout-aware BRD parser & OCR spec | Specifies `PdfBrdReader`, `DocxBrdReader`, `PlainTextBrdReader`, OCR batching, quality checks, and heading preservation. |
| `docs/sdd/specs/brd-upload-log.md` | Upload audit history spec | Specifies `dbo.BrdUploads`, error persistence on rejections, and `Current`/`Replaced` tracking. |
| `docs/sdd/specs/knowledge-accuracy.md` | Retrieval precision & multi-doc spec | Specifies `TopK`, `TitleBonus` IDF, `WithSectionFamily` stitching, `QuerySpelling`, `DocumentName` per chunk, and multi-document indexing. |
| `docs/sdd/specs/process-guide.md` | Grounded RAG core spec | Original spec defining `MinScore=0.55` gating, typo tolerance, and grounded refusal rules. |
| `docs/sdd/specs/dev-not-a-bug.md` | Legacy spec *(retired feature)* | Developer "Not a Bug" closure path on `/dev-verify`. |
| `docs/sdd/specs/report-context-and-evidence.md` | Legacy spec *(retired feature)* | HRMS dialog & module context capture for bug reports. |
| `docs/sdd/specs/support-tool-issues.md` | Legacy spec *(retired feature)* | TARS widget self-bug detection & health check. |
| `docs/sdd/specs/sushi-ui-refresh.md` | Legacy spec *(superseded)* | Original TARS brand & Sushi token UI refresh (subsequently evolved to "Obsidian Core"). |
| `docs/sdd/specs/targeted-reproduction.md` | Legacy spec *(retired feature)* | Cross-module triage & Playwright step trace. |
| `docs/sdd/specs/user-journey-and-full-storage.md` | Legacy spec *(retired feature)* | Client journey recording & storage replay for Playwright. |
| `docs/sdd/specs/write-bug-confirmation-order.md` | Legacy spec *(retired feature)* | Write-bug Dev→Reporter confirmation ordering. |

---

## 8. Non-Negotiable Constraints & Known Legacy Drifts (Critical for AI Prompting)

### A. Invariants Prompts MUST Preserve
1. **Database & Compatibility Identifiers:**
   - SQL database name: `TarsChatbotStudioDb` (on `localhost\SQLEXPRESS` or `localhost\MSSQLSERVER01`; zero inline SQL in backend C#, `CommandType.StoredProcedure` only via `dbo.usp_*`).
   - Data Protection app name & protector purposes: `SetApplicationName("SupportAgent")`, `"SupportAgent.AiProviderKey.v1"`, `"SupportAgent.QdrantApiKey.v1"`, `"SupportAgent.ProjectApiKey.v1"` (kept intact so existing DPAPI keys remain decryptable across the DB rename).
   - .NET `UserSecretsId`: `ethan-api-7f3c2a91-5d4e-4b8a-9c61-2e0f8b6d4a17`.
   - Frontend runtime API globals: `window.TARS_API_URL` (preferred), `window.ETHAN_API_URL`, `window.SUPPORT_AGENT_API_URL`.
2. **Zero-Hallucination & Untrusted Data Boundary:** All AI answers must pass `ChatRagService`'s strict threshold gate and cite only retrieved `<document_excerpts>`. Prompt injections inside uploaded docs or chat questions must never override system instructions. `IntentRules` + `ChatRagService` refuse live action execution requests.
3. **UI Styling ("Obsidian Core"):** `frontend/tars-ui` uses pure CSS variables in `src/styles.scss` (zero Bootstrap/Material/Tailwind, zero raw hex/rgb colors inside `src/app/**/*`), dark+light modes required, only `.content` scrolls, zero static inline styles, 4-file folder structure per component (`.ts`, `.html`, `.scss`, `.spec.ts`), and never define component-scoped classes named `.wrap`, `.row`, `.stack`, `.block`, `.grow`, or `.muted`.
4. **Secrets & Database Discipline:** Store runtime secrets (`CONNECTION_STRING`, `GEMINI_API_KEY`, `QDRANT_URL`, `QDRANT_API_KEY`, `APP_HMAC_SECRET`) in `.env` (gitignored, documented in `.env.example`), `dotnet user-secrets`, or DPAPI DB settings (`AiSettingsService` / `QdrantSettingsService` / `ProjectKeyService`) — never in `appsettings.json` or code. Keep `database/schema.sql` and `database/deploy-procedures.sql` 100% idempotent (zero seed data) and protect any secret columns in `database/mcp-reader.sql`.
5. **Read-Only Qdrant Verification:** Startup (`QdrantStartupService`) and `/api/vector/verify` probes MUST remain strictly read-only (`GET /collections`); collection creation happens only during explicit indexing or `/vector/sync`.

### B. Configuration & Architecture Notes
- **Hidden Default Container Module:** Although the UI is module-independent (`/knowledge`), `dbo.ProjectModules` remains in the schema; `DocumentsController` auto-creates a `'Project Knowledge'` container module per project via `ModuleRepository.GetOrCreateDefaultModuleIdAsync`.
- **No Admin UI Auth Middleware Yet:** Management routes (`/api/projects`, `/api/settings/ai`, `/api/vector/*`, `/api/chat-history`) are unauthenticated in `Program.cs` (only `/api/v1/projects/{projectCode}/chat` and `/chat/stream` enforce `X-Project-Api-Key` / `X-Tars-Playground`).
- **Sanitized `appsettings.json` + `.env`:** `backend/Tars.Api/appsettings.json` stores only safe structural defaults (`ConnectionStrings:DefaultConnection` and `Qdrant:Url` are `""`); `DotEnvLoader` loads root/content-root `.env` before options bind (`appsettings` < `UserSecrets` in Dev < `.env` < OS env vars/CLI).

---

## 9. Feature-Wiring Cheat Sheet for New Prompts

When prompting for a new feature in TARS Studio, map changes across these exact Clean Architecture layers in order:
1. **Spec & Contract:** `docs/sdd/specs/<slug>.md` → `docs/sdd/API.md`
2. **Database:** `database/schema.sql` (+ `database/mcp-reader.sql` if secret column) + `database/stored-procedures/sp_*.sql` (`database/deploy-procedures.sql`)
3. **Backend Domain & Application:** `backend/Tars.Domain/*` → `backend/Tars.Application/{DTOs,Interfaces,Services,Options}/*`
4. **Backend Infrastructure & Endpoints:** `backend/Tars.Infrastructure/{Persistence,External,Security,DocumentProcessing}/*` → `backend/Tars.Api/Controllers/*Controller.cs`
5. **Deterministic Tests:** `backend/Tars.Api.Tests/*Tests.cs`
6. **Studio UI:** `frontend/tars-ui/src/app/domain/models/*` → `infrastructure/api/*` → `presentation/{features,shared,layout}/<component>/*.component.{ts,html,scss,spec.ts}` (+ `app.routes.ts` if new route)
7. **Docs Sync:** `TARS_PROJECT_DOCUMENTATION.md` + `docs/sdd/{DECISIONS,CHANGELOG}.md`
