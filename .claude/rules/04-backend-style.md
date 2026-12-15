---
paths:
  - "backend/**/*.cs"
  - "backend/**/*.csproj"
---

# Backend Style (ASP.NET Core .NET 10)

## Clean Architecture Layering
- **Rule:** Follow strict 4-project dependency inversion across `backend/Tars.sln`: `Tars.Domain` (entities, catalogs, enums, exceptions, math/text — zero dependencies) ← `Tars.Application` (interfaces, DTOs, options, `ChatRagService`, `RagDocumentService`, DI) ← `Tars.Infrastructure` (Npgsql + Dapper repos, `DotEnvLoader`, DPAPI security, Gemini/Supabase `pgvector`/Storage clients, `DocumentProcessing/Brd`, DI) ← `Tars.Api` (thin `Controllers/`, `ExceptionHandlingMiddleware`, `Program.cs` composition root).

## Data Access (Parameterized PostgreSQL via Npgsql + Dapper)
- **Rule:** Every repository in `Tars.Infrastructure/Persistence/*Repository.cs` uses `NpgsqlConnection` from `IDbConnectionFactory` (`NpgsqlDataSource`) with parameterized Dapper queries and explicit transactions (`BeginTransactionAsync`). Document and image binary payloads live in private Supabase Storage buckets via `ISupabaseStorageService`, with Postgres holding metadata + storage paths.

## Configuration & `.env` Secrets
- **Rule:** Options classes in `Tars.Application/Options/Options.cs` bound from configuration. Secrets (`CONNECTION_STRING`, `SUPABASE_URL`, `SUPABASE_SERVICE_ROLE_KEY`, `GEMINI_API_KEY`, `APP_HMAC_SECRET`) live in root `.env` (loaded via `DotEnvLoader`), `dotnet user-secrets`, or OS env vars — never inside `appsettings.json` or source files.

## AI Calls
- **Rule:** All Gemini access goes through `GeminiClientService` (retry on 429/503, fallback models, `MockGemini` for offline work). A model whose daily quota is used up is parked for 15 minutes (`UsageTrackingService`), never retried in a loop.

## Errors & Logging
- **Rule:** Return `ApiError` / `ProblemDetails`-style errors with clear messages; log with structured templates, never log secrets, tokens, or connection strings with passwords.

## Naming Stability
- **Rule:** Keep `SetApplicationName("SupportAgent")` and existing DPAPI protector strings (`"SupportAgent.AiProviderKey.v1"`, `"SupportAgent.ProjectApiKey.v1"`) so encrypted keys remain decryptable across upgrades.

## BRD Reading
- **Rule:** All BRD parsing lives in `Tars.Infrastructure/DocumentProcessing/Brd/`. Keep it pure and testable: readers return `BrdBlock`, `BrdChunker` makes chunks, only `BrdDocumentReader` talks to Gemini (OCR). User-facing file problems throw `BrdReadException` (→ 400). Never index a page whose text layer failed `TextQualityAnalyzer`; OCR it or skip it with a warning.
