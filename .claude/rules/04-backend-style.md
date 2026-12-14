---
paths:
  - "backend/**/*.cs"
  - "backend/**/*.csproj"
---

# Backend Style (ASP.NET Core .NET 10)

## Clean Architecture Layering
- **Rule:** Follow strict 4-project dependency inversion across `backend/Tars.sln`: `Tars.Domain` (entities, catalogs, enums, exceptions, math/text — zero dependencies) ← `Tars.Application` (interfaces, DTOs, options, `ChatRagService`, `RagDocumentService`, DI) ← `Tars.Infrastructure` (Stored-Procedure Dapper repos, `DotEnvLoader`, DPAPI security, Gemini/Qdrant clients, `DocumentProcessing/Brd`, DI) ← `Tars.Api` (thin `Controllers/`, `ExceptionHandlingMiddleware`, `Program.cs` composition root).

## Data Access (Stored Procedures Only)
- **Rule:** Every Dapper repository call in `Tars.Infrastructure/Persistence/*Repository.cs` MUST invoke a `dbo.usp_*` Stored Procedure with `commandType: CommandType.StoredProcedure` and `DynamicParameters` (using `TvpParameters` for batch inserts/ID lists). Zero inline T-SQL (`SELECT`, `INSERT`, `UPDATE`, `DELETE`) in C#. Connections come from `IDbConnectionFactory` (`TarsChatbotStudioDb`).

## Configuration & `.env` Secrets
- **Rule:** Options classes in `Tars.Application/Options/Options.cs` bound from configuration. Secrets (`CONNECTION_STRING`, `GEMINI_API_KEY`, `QDRANT_URL`, `QDRANT_API_KEY`, `APP_HMAC_SECRET`) live in root `.env` (loaded via `DotEnvLoader`), `dotnet user-secrets`, or OS env vars — never inside `appsettings.json` or source files.

## AI Calls
- **Rule:** All Gemini access goes through `GeminiClientService` (retry on 429/503, fallback models, `MockGemini` for offline work). Exactly six AI touchpoints exist (see `docs/FLOW_AND_UX_PLAN.md` §5; 5 = BRD OCR, `specs/brd-reader.md`; 6 = help-assistant answers, `specs/process-guide.md`); adding a seventh needs a spec. A model whose daily quota is used up is parked for 15 minutes (`GeminiClientService.Usable`), never retried in a loop.

## Errors & Logging
- **Rule:** Return `ProblemDetails`-style errors with clear messages; log with structured templates (`{TicketCode}`), never log secrets, tokens or full cURLs with credentials.

## Naming Stability
- **Rule:** Keep `SetApplicationName("SupportAgent")` and existing DPAPI protector strings (`"SupportAgent.AiProviderKey.v1"`, `"SupportAgent.QdrantApiKey.v1"`, `"SupportAgent.ProjectApiKey.v1"`) so encrypted keys remain decryptable across the `SupportAgentDb` → `TarsChatbotStudioDb` migration.

## BRD Reading
- **Rule:** All BRD parsing lives in `Tars.Infrastructure/DocumentProcessing/Brd/`. Keep it pure and testable: readers return `BrdBlock(Page, Section, Text)`, `BrdChunker` makes chunks, only `BrdDocumentReader` talks to Gemini (OCR). User-facing file problems throw `BrdReadException` (→ 400). Never index a page whose text layer failed `TextQualityAnalyzer`; OCR it or skip it with a warning.
- **Example:** Supporting `.odt` = a new `OdtBrdReader` returning blocks + a signature rule in `BrdFileType`; `RagDocumentService` does not change.
