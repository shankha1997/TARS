<div align="center">

<img src="docs/brand/tars-logo.svg" width="96" alt="TARS logo">

# TARS — Multi-Project AI Chatbot API Studio

**High-speed, zero-hallucination AI Chatbot API platform grounded strictly in your uploaded SOPs, BRDs, PRDs, and technical guides.**

</div>

TARS transforms uploaded project documentation (`.pdf`, `.docx`, `.md`, `.txt`) into dedicated, authenticated **REST & SSE streaming Chatbot APIs** (`/api/v1/projects/{projectCode}/chat`). It extracts section-aware text chunks, tables, OCR'd scanned pages, and embedded diagrams/screenshots (`ModuleDocImages`), indexes hybrid semantic + lexical vectors in **Qdrant Cloud** (`tars_brd_chunks`, `gemini` 768-d + `mock` 256-d Cosine named vectors, with automatic SQL Server fallback), enforces strict vector score gating (`StrictnessThreshold`) to eliminate hallucination, tracks real-time per-model token & remaining-quota telemetry, and persists every conversation in **Chat History**.

```
backend/Tars.Api/       ASP.NET Core Web API (.NET 10) — Controllers · Data (Dapper) · Models · Services · Workers
backend/Tars.Api.Tests/ xUnit deterministic test suite (RAG gating, visual extraction, signed URLs, Qdrant, usage)
frontend/tars-ui/       Angular 22 standalone SPA ("Obsidian Core" Dark + Light theme)
database/               schema.sql (idempotent DDL, 10 tables) · mcp-reader.sql (read-only MCP user)
tools/mcp/tars-sql/     Read-only SQL Server MCP server
```

## Prerequisites
| Tool | Version / Details |
|---|---|
| SQL Server | 2019 / 2022 / 2025 (`SupportAgentDb`), `sqlcmd` on PATH |
| .NET SDK | 10.0 |
| Node.js / npm | Node 20.19+ / npm 10+ |
| Qdrant Cloud | Managed Qdrant cluster (`Qdrant:Url`, `tars_brd_chunks`), API key DPAPI-encrypted via UI or `QDRANT_API_KEY`; automatic SQL fallback when offline |
| Gemini API key | Configured securely in the **AI Settings & Usage** UI (DPAPI-encrypted at rest) or via `dotnet user-secrets` |

## 1. Database Setup
```powershell
sqlcmd -S "localhost\MSSQLSERVER01" -E -C -b -i database\schema.sql
sqlcmd -S "localhost\MSSQLSERVER01" -E -C -b -i database\mcp-reader.sql
```
The DDL script is 100% idempotent with zero seed data.

## 2. Secrets & Configuration (`backend/Tars.Api/appsettings.json`)
Plaintext API keys never live in `appsettings.json`. You can configure your Gemini API key directly in the Admin UI (**Connect Gemini Key** / **AI Settings & Usage**), which stores it encrypted via ASP.NET Core Data Protection (`SetApplicationName("SupportAgent")`, DPAPI on Windows), or via `dotnet user-secrets`:

```powershell
dotnet user-secrets set "Gemini:ApiKey" "<key>" --project backend\Tars.Api
dotnet user-secrets set "App:HmacSecret" "<random 32+ chars>" --project backend\Tars.Api
dotnet user-secrets set "Qdrant:ApiKey" "<qdrant-api-key>" --project backend\Tars.Api
```

Or configure the Qdrant Cloud API key directly in **AI Settings & Usage** (DPAPI-encrypted in `SupportAgentDb`) or set `QDRANT_URL` / `QDRANT_API_KEY` in your environment. When no Gemini or Qdrant key is configured, TARS operates cleanly in deterministic local Mock / SQL RAG fallback mode.

## 3. Run Locally
```powershell
dotnet run --project backend\Tars.Api          # http://localhost:5055  · Swagger /swagger
cd frontend\tars-ui; npm install; npm start   # http://localhost:4200
```

## 4. Studio Navigation
1. **Command Center (`/dashboard`)** — Live Gemini & Qdrant Cloud health, active model remaining quota gauge, KPI overview, and project quick-launch cards.
2. **Projects & APIs (`/projects`)** — Project CRUD, strictness threshold slider, visual attachment settings, API key reveal/rotation (`tars_pk_...`), and copyable cURL / JS Fetch / Angular / C# snippets.
3. **Knowledge Base (`/knowledge`)** — Direct project-level drag-and-drop multi-document batch upload (up to 50 `.pdf`, `.docx`, `.md`, `.txt` files altogether, max 30 MB/file — independent of modules), Qdrant Cloud vector sync, per-document/project re-indexing, upload audit log, and Chunk & Visual Inspector with lightbox zoom.
4. **Chat Playground (`/playground`)** — Real-time SSE streaming Q&A, optional document scoping, Analysis Mode & Model switcher (`Fast · 3.5 Flash-Lite`, `Balanced · 3.8 Flash`, `Deep · 4 Hydrogen`, `Precision · 4 Neon`), inline SOP/BRD visual examples, citations, and deterministic out-of-scope refusals.
5. **Chat History (`/history`)** — Searchable session replay across Playground and External API calls with re-signed visual links, rename/delete, and one-click **Continue in Playground**.
6. **AI Settings & Usage (`/settings`)** — Encrypted Gemini key validation + live model discovery, global model/mode profiles, Free/Paid/Custom RPM/RPD/TPM limits, 7-day SVG telemetry chart, and Qdrant Cloud DPAPI key management, read-only verification & sync.

## 5. Build & Test Verification
```powershell
dotnet build backend\Tars.sln
dotnet test backend\Tars.Api.Tests
cd frontend\tars-ui; npm run build
```
