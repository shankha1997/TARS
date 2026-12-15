# Spec: Supabase Migration (PostgreSQL, pgvector & Storage)

**Status:** Approved · **Owner:** Shankha · **Date:** 2026-12-15

## 1. Problem
TARS previously required two separate infrastructure stores alongside Gemini: local SQL Server (`TarsChatbotStudioDb` with T-SQL stored procedures, TVPs, and `VARBINARY(MAX)` blobs) and external Qdrant Cloud (`tars_brd_chunks`). Moving completely to **Supabase** consolidates relational persistence (PostgreSQL), vector retrieval (`pgvector`), and document/image binary storage (Supabase Storage) onto one managed cloud backend accessed from the `.NET 10` API.

## 2. Users & scenarios
- As a TARS operator, I want the `.NET 10` API to connect directly to Supabase PostgreSQL via `Npgsql` (Session Pooler), store uploaded BRDs/SOPs and extracted diagrams in private Supabase Storage buckets, and run dual-space vector similarity search via `pgvector`—with zero dependency on SQL Server or Qdrant Cloud.

## 3. Acceptance criteria
- **AC-1** Given Supabase PostgreSQL is configured in `.env`, when the API starts, then `PgVectorStartupService` verifies Postgres + `extensions.vector` connectivity read-only without SQL Server or Qdrant.
- **AC-2** Given a project exists, when a user uploads documents via `/api/projects/{projectId}/documents(/batch)`, then chunks + `gemini_vec`/`mock_vec` vectors are saved in `public.module_doc_chunks`, file/image binaries are uploaded to private Supabase Storage buckets (`tars-files`, `tars-images`), and metadata/storage paths are stored in Postgres.
- **AC-3** Given indexed documents, when a user queries `/api/v1/projects/{projectCode}/chat(/stream)` or requests signed `/api/v1/documents/{token}` or `/api/v1/doc-images/{token}`, then `ChatRagService` retrieves top-k candidates from `pgvector` (falling back to in-memory lexical search on `mock_vec`/chunks if needed), streams grounded answers, and serves binaries from Supabase Storage.
- **AC-4** Given a document or project is deleted, then both Postgres rows and corresponding Supabase Storage objects are cleaned up.
- **AC-5** `Microsoft.Data.SqlClient`, SQL Server scripts/TVPs, `tools/mcp/tars-sql/`, and Qdrant Cloud services are completely removed, and `dotnet build`, `dotnet test`, `npm run build`, and `npm test` pass.

## 4. Ticket lifecycle impact
None (legacy ticket subsystem was previously retired).

## 5. API contract changes
- Public endpoints (`/api/v1/projects/{projectCode}/chat`, `/chat/stream`, `/health`, `/documents/{token}`, `/doc-images/{token}`) keep their exact schemas (`VectorProvider` reports `"Supabase pgvector"`).
- Management endpoints (`/api/dashboard/summary`, `/api/projects/*`, `/api/projects/{id}/documents*`, `/api/chat-history*`, `/api/usage/summary`, `/api/analytics`, `/api/settings/ai`) keep their contracts.
- `/api/vector/settings`, `/api/vector/verify`, `/api/vector/sync`, and `/api/projects/{id}/vector/sync` now reflect **Supabase `pgvector`** status and backfill embeddings in `public.module_doc_chunks` without external cluster URL or Qdrant API key settings.

## 6. Data changes
- New `database/supabase/001_schema.sql`: enables `extensions.vector`, creates 10 `snake_case` tables (`ai_provider_settings`, `projects`, `project_modules`, `module_doc_chunks` with `gemini_vec vector(768)` + `mock_vec vector(256)` + HNSW cosine indexes, `module_doc_images`, `module_document_files`, `brd_uploads`, `chat_sessions`, `chat_messages`, `api_usage_logs`), enables RLS on all `public` tables (revoking `anon`/`authenticated` access), and creates private Storage buckets `tars-files` and `tars-images`.
- Removes SQL Server `database/schema.sql`, `database/deploy-procedures.sql`, `database/mcp-reader.sql`, `database/stored-procedures/*.sql`, and `tools/mcp/tars-sql/`.

## 7. UI
- Update Settings (`/settings`), Dashboard (`/dashboard`), Sidebar, and Chat streaming status copy from "Qdrant Cloud / SQL RAG" to "Supabase pgvector / Lexical RAG", removing the Qdrant API key & cluster URL inputs while keeping Verify pgvector and Backfill All Vectors actions.

## 8. Emails & AI
None (no new AI touchpoints; uses existing 4 Gemini operations).

## 9. Security & safety
- Secrets (`CONNECTION_STRING` with DB password, `SUPABASE_SERVICE_ROLE_KEY`, `GEMINI_API_KEY`, `APP_HMAC_SECRET`) live strictly in gitignored `.env`, never in `appsettings.json`, code, or chat.
- Private Storage buckets (`public = false`) are accessed only by `.NET` backend using `apikey: <sb_secret_...>`.
- RLS is enabled on all `public` tables with `anon` and `authenticated` privileges revoked.

## 10. Out of scope
- Supabase Auth user login / multi-tenant UI accounts (deferred).
- Migrating data from local SQL Server (starting fresh).

## 11. Open questions / assumptions
- **Assumption:** Existing Windows DPAPI keys remain valid on the Windows host via `SetApplicationName("SupportAgent")`; fresh Supabase DB starts empty.

## 12. Verification plan
- Apply Supabase migration via `supabase_mcp`, check `get_advisors` (`security` + `performance`).
- Run `dotnet build`, `dotnet test`, Angular `npm run build` + `npm test`.
- Verify live Supabase connectivity, Storage upload/download/delete, `pgvector` upsert/query, and `/api/dashboard/summary` + `/api/vector/verify`.
