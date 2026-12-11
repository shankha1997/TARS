---
paths:
  - "backend/**/*.cs"
  - "backend/**/*.csproj"
---

# Backend Style (ASP.NET Core .NET 10)

## Layering
- **Rule:** Controllers (`Controllers/`) stay thin: validate input, call a service or repository, return DTOs from `Models/Dtos.cs`. Business flow lives in `Services/TicketWorkflowService.cs`; long work goes to `Workers/` through `TicketJobQueue`, never inside a request.
- **Example:** A new "reassign ticket" action: `TicketsController` → `TicketWorkflowService.ReassignAsync` → `TicketRepository`.

## Data Access
- **Rule:** Dapper with parameterised SQL in `Data/*Repository.cs` only. Never concatenate user input into SQL. Connections come from `IDbConnectionFactory`.

## Configuration & Secrets
- **Rule:** Options classes in `Models/Options.cs` bound from configuration. Secrets come from user-secrets / environment variables, never hard-coded. `App:MaskAuthHeadersInCurl` controls whether captured cURLs keep auth headers.

## AI Calls
- **Rule:** All Gemini access goes through `GeminiClientService` (retry on 429/503, fallback models, `MockGemini` for offline work). Exactly six AI touchpoints exist (see `docs/FLOW_AND_UX_PLAN.md` §5; 5 = BRD OCR, `specs/brd-reader.md`; 6 = help-assistant answers, `specs/process-guide.md`); adding a seventh needs a spec. A model whose daily quota is used up is parked for 15 minutes (`GeminiClientService.Usable`), never retried in a loop.

## Errors & Logging
- **Rule:** Return `ProblemDetails`-style errors with clear messages; log with structured templates (`{TicketCode}`), never log secrets, tokens or full cURLs with credentials.

## Naming Stability
- **Rule:** Keep `SetApplicationName("SupportAgent")` and the `SupportAgent.ReporterToken.v1` protector purpose even though the product is now TARS: changing them makes stored reporter tokens undecryptable.

## BRD Reading
- **Rule:** All BRD parsing lives in `Services/Brd/` (ported from `D:\Reader`). Keep it pure and testable: readers return `BrdBlock(Page, Section, Text)`, `BrdChunker` makes chunks, only `BrdDocumentReader` talks to Gemini (OCR). User-facing file problems throw `BrdReadException` (→ 400). Never index a page whose text layer failed `TextQualityAnalyzer`; OCR it or skip it with a warning.
- **Example:** Supporting `.odt` = a new `OdtBrdReader` returning blocks + a signature rule in `BrdFileType`; `RagDocumentService` does not change.
