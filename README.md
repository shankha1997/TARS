<div align="center">

<img src="docs/brand/tars-logo-192.png" width="96" alt="TARS Studio Logo">

# TARS — Multi-Project AI Chatbot API Studio

**High-speed, zero-hallucination AI Chatbot API platform grounded strictly in your uploaded SOPs, BRDs, PRDs, and technical guides.**

</div>

TARS transforms uploaded project documentation (`.pdf`, `.docx`, `.md`, `.txt`) into dedicated, authenticated **REST & SSE streaming Chatbot APIs** (`/api/v1/projects/{projectCode}/chat`). It extracts section-aware text chunks, tables, OCR'd scanned pages, and embedded diagrams/screenshots (`ModuleDocImages`), indexes hybrid semantic + lexical vectors in **Qdrant Cloud** (`tars_brd_chunks`, `gemini` 768-d + `mock` 256-d Cosine named vectors, with automatic SQL Server fallback), enforces strict vector score gating (`StrictnessThreshold`) to eliminate hallucination, tracks real-time per-model token & remaining-quota telemetry, and persists every conversation in **Chat History**.

```text
backend/
  Tars.Domain/           Zero-dependency entities, catalogs, enums, domain exceptions, math/text helpers
  Tars.Application/      DTOs, repository/service interfaces, RAG & document services, options, DI
  Tars.Infrastructure/   Stored-procedure Dapper repos, .env loader, DPAPI security, Gemini/Qdrant clients, BRD parsers
  Tars.Api/              ASP.NET Core Web API (.NET 10) composition root, thin controllers & exception middleware
  Tars.Api.Tests/        xUnit deterministic test suite (RAG gating, visual extraction, Clean Architecture, .env, Qdrant)
frontend/tars-ui/        Angular 22 Clean Architecture SPA ("Obsidian Core" Dark + Light theme) with 4-file components & Vitest specs
database/
  schema.sql             Idempotent DDL for TarsChatbotStudioDb (10 tables, 9 explicit indexes)
  deploy-procedures.sql  Idempotent TVPs & 59 dbo.usp_* Stored Procedures across database/stored-procedures/
  mcp-reader.sql         Read-only SQL MCP login & denied secret columns
tools/mcp/tars-sql/      Read-only SQL Server MCP server
```

## Prerequisites
| Tool | Version / Details |
|---|---|
| SQL Server | 2019 / 2022 / 2025 (`TarsChatbotStudioDb` on `localhost\SQLEXPRESS` or `localhost\MSSQLSERVER01`), `sqlcmd` on PATH |
| .NET SDK | 10.0 |
| Node.js / npm | Node 20.19+ / npm 10+ |
| Qdrant Cloud | Managed Qdrant cluster (`QDRANT_URL`, `tars_brd_chunks`), API key DPAPI-encrypted via UI or `QDRANT_API_KEY`; automatic SQL fallback when offline |
| Gemini API key | Configured via `.env` (`GEMINI_API_KEY`), ASP.NET Core User Secrets, or the **AI Settings & Usage** UI (DPAPI-encrypted at rest) |

## 1. Database Setup
```powershell
sqlcmd -S "localhost\SQLEXPRESS" -E -C -b -i database\schema.sql
sqlcmd -S "localhost\SQLEXPRESS" -E -C -b -i database\deploy-procedures.sql
sqlcmd -S "localhost\SQLEXPRESS" -E -C -b -i database\mcp-reader.sql
```
*(Replace `localhost\SQLEXPRESS` with `localhost\MSSQLSERVER01` if using that named instance.)*

Both `schema.sql` and `deploy-procedures.sql` are 100% idempotent with zero seed data. All backend Dapper calls execute `dbo.usp_*` Stored Procedures with `CommandType.StoredProcedure` — there is zero inline T-SQL in C# repositories.

## 2. Secrets & `.env` Configuration
Plaintext API keys, connection strings, and secrets never live in `backend/Tars.Api/appsettings.json`. Copy `.env.example` to `.env` at the repository root and fill in your environment values:

```powershell
Copy-Item .env.example .env
```

Supported `.env` variables (loaded early by `DotEnvLoader` in `backend/Tars.Api/Program.cs`):
- `CONNECTION_STRING` → `ConnectionStrings:DefaultConnection`
- `GEMINI_API_KEY` → `Gemini:ApiKey`
- `QDRANT_URL` → `Qdrant:Url`
- `QDRANT_API_KEY` → `Qdrant:ApiKey`
- `APP_HMAC_SECRET` → `App:HmacSecret`

You can also configure Gemini & Qdrant API keys directly in the Admin UI (**Connect Gemini Key** / **AI Settings & Usage**), which stores them encrypted via ASP.NET Core Data Protection (`SetApplicationName("SupportAgent")`, DPAPI on Windows), or via `dotnet user-secrets`. When no Gemini or Qdrant key is configured, TARS operates cleanly in deterministic local Mock / SQL RAG fallback mode.

## 3. Run Locally
```powershell
dotnet run --project backend\Tars.Api          # http://localhost:5055 · Swagger /swagger
cd frontend\tars-ui; npm install; npm start   # http://localhost:4200
```

## 4. Studio Navigation
1. **Command Center (`/dashboard`)** — Live Gemini & Qdrant Cloud health, active model remaining quota gauge, KPI overview, and project quick-launch cards.
2. **Projects & APIs (`/projects`)** — Project CRUD, strictness threshold slider, visual attachment settings, API key reveal/rotation (`tars_pk_...`), and copyable cURL / JS Fetch / Angular / C# snippets.
3. **Knowledge Base (`/knowledge`)** — Direct project-level drag-and-drop multi-document batch upload (up to 50 `.pdf`, `.docx`, `.md`, `.txt` files altogether, max 30 MB/file), Qdrant Cloud vector sync, per-document/project re-indexing, upload audit log, and Chunk & Visual Inspector with lightbox zoom.
4. **Chat Playground (`/playground`)** — Real-time SSE streaming Q&A, optional document scoping, Analysis Mode & Model switcher (`Fast · 3.5 Flash-Lite`, `Balanced · 3.8 Flash`, `Deep · 4 Hydrogen`, `Precision · 4 Neon`), inline SOP/BRD visual examples, citations, and deterministic out-of-scope refusals.
5. **Chat History (`/history`)** — Searchable session replay across Playground and External API calls with re-signed visual links, rename/delete, and one-click **Continue in Playground**.
6. **AI Settings & Usage (`/settings`)** — Encrypted Gemini key validation + live model discovery, global model/mode profiles, Free/Paid/Custom RPM/RPD/TPM limits, 7-day SVG telemetry chart, and Qdrant Cloud DPAPI key management, read-only verification & sync.

## 5. Build & Test Verification
```powershell
dotnet build backend\Tars.sln
dotnet test backend\Tars.Api.Tests --no-build
cd frontend\tars-ui; npm run build; npm test
```
