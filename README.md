<div align="center">

<img src="docs/brand/tars-logo-192.png" width="96" alt="TARS Studio Logo">

# TARS — Multi-Project AI Chatbot API Studio

**High-speed, zero-hallucination AI Chatbot API platform grounded strictly in your uploaded SOPs, BRDs, PRDs, and technical guides.**

</div>

TARS transforms uploaded project documentation (`.pdf`, `.docx`, `.md`, `.txt`) into dedicated, authenticated **REST & SSE streaming Chatbot APIs** (`/api/v1/projects/{projectCode}/chat`). It extracts section-aware text chunks, tables, OCR'd scanned pages, and embedded diagrams/screenshots (`module_doc_images`), stores original documents and visuals in private **Supabase Storage** buckets (`tars-files`, `tars-images`), indexes hybrid semantic + lexical vectors in **Supabase `pgvector`** (`gemini_vec` 768-d + `mock_vec` 256-d HNSW cosine indexes, with automatic in-memory lexical fallback), enforces strict vector score gating (`StrictnessThreshold`), tracks real-time per-model token & remaining-quota telemetry, and persists every conversation in **Chat History**.

```text
backend/
  Tars.Domain/           Zero-dependency entities, catalogs, enums, domain exceptions, math/text helpers
  Tars.Application/      DTOs, repository/service interfaces, RAG & document services, options, DI
  Tars.Infrastructure/   Npgsql + Dapper repos, .env loader, DPAPI security, Gemini/Supabase pgvector/Storage clients, BRD parsers
  Tars.Api/              ASP.NET Core Web API (.NET 10) composition root, thin controllers & exception middleware
  Tars.Api.Tests/        xUnit deterministic test suite (RAG gating, visual extraction, Clean Architecture, .env, Supabase)
frontend/tars-ui/        Angular 22 Clean Architecture SPA ("Nebula Glass" Dark + Light theme) with 4-file components & Vitest specs
database/
  supabase/001_schema.sql  Idempotent PostgreSQL 17 + pgvector + RLS + Storage bucket DDL (10 tables, zero seed data)
```

## Prerequisites
| Tool | Version / Details |
|---|---|
| Supabase | PostgreSQL 17 with `extensions.vector` (`pgvector`), Session Pooler connection string, and private Storage buckets (`tars-files`, `tars-images`) |
| .NET SDK | 10.0 (`Npgsql` 9.0.5 + `Dapper`) |
| Node.js / npm | Node 20.19+ / npm 10+ |
| Gemini API key | Configured via `.env` (`GEMINI_API_KEY`), ASP.NET Core User Secrets, or the **AI Settings & Usage** UI (DPAPI-encrypted at rest) |

## 1. Database & Storage Setup
Run `database/supabase/001_schema.sql` in the Supabase SQL Editor (or via Supabase MCP `apply_migration`). It is 100% idempotent with zero seed data, enables `extensions.vector`, creates all 10 `public.*` tables with RLS enabled, and provisions private `tars-files` and `tars-images` Storage buckets.

## 2. Secrets & `.env` Configuration
Plaintext API keys, connection strings, and secrets never live in `backend/Tars.Api/appsettings.json`. Copy `.env.example` to `.env` at the repository root and fill in your environment values:

```powershell
Copy-Item .env.example .env
```

Supported `.env` variables (loaded early by `DotEnvLoader` in `backend/Tars.Api/Program.cs`):
- `CONNECTION_STRING` → `ConnectionStrings:DefaultConnection` (Supabase Session Pooler URI/connection string on port `5432`)
- `SUPABASE_URL` → `Supabase:Url`
- `SUPABASE_SERVICE_ROLE_KEY` → `Supabase:ServiceRoleKey` (`sb_secret_...` or legacy `service_role` key; server-side only)
- `SUPABASE_PUBLISHABLE_KEY` → `Supabase:PublishableKey`
- `SUPABASE_FILES_BUCKET` / `SUPABASE_IMAGES_BUCKET` → `tars-files` / `tars-images`
- `GEMINI_API_KEY` → `Gemini:ApiKey`
- `APP_HMAC_SECRET` → `App:HmacSecret`

You can also configure Gemini API keys directly in the Admin UI (**Connect Gemini Key** / **AI Settings & Usage**), which stores them encrypted via ASP.NET Core Data Protection (`SetApplicationName("SupportAgent")`, DPAPI on Windows), or via `dotnet user-secrets`.

## 3. Run Locally
```powershell
dotnet run --project backend\Tars.Api          # http://localhost:5055 · Swagger /swagger
cd frontend\tars-ui; npm install; npm start   # http://localhost:4200
```

## 4. Studio Navigation
1. **Command Center (`/dashboard`)** — Live Gemini & Supabase `pgvector` health, active model remaining quota gauge, KPI overview, and project quick-launch cards.
2. **Projects & APIs (`/projects`)** — Project CRUD, strictness threshold slider, visual attachment settings, API key reveal/rotation (`tars_pk_...`), and copyable cURL / JS Fetch / Angular / C# snippets.
3. **Knowledge Base (`/knowledge`)** — Direct project-level drag-and-drop multi-document batch upload (up to 50 `.pdf`, `.docx`, `.md`, `.txt` files altogether, max 30 MB/file), `pgvector` sync, per-document/project re-indexing, upload audit log, and Chunk & Visual Inspector with lightbox zoom.
4. **Chat Playground (`/playground`)** — Real-time SSE streaming Q&A, optional document scoping, Analysis Mode & Model switcher, inline SOP/BRD visual examples, citations, and deterministic out-of-scope refusals.
5. **Chat History (`/history`)** — Searchable session replay across Playground and External API calls with re-signed visual links, rename/delete, and one-click **Continue in Playground**.
6. **AI Settings & Usage (`/settings`)** — Encrypted Gemini key validation + live model discovery, global model/mode profiles, Free/Paid/Custom RPM/RPD/TPM limits, 7-day SVG telemetry chart, and Supabase `pgvector` verification & sync.

## 5. Build & Test Verification
```powershell
dotnet build backend\Tars.sln
dotnet test backend\Tars.Api.Tests --no-build
cd frontend\tars-ui; npm run build; npm test
```
