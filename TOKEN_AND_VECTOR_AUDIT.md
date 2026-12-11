# TARS — Gemini Token Consumption & Vector/RAG Retrieval Technical Audit

> **Scope & Verification:** Every file path, method name, constant, SQL query, config key, and character/byte calculation in this audit is derived directly from inspecting `backend/Tars.Api/` and `database/schema.sql`. No secrets or API keys are included.

---

## Section 1: Token Consumption Audit (Every AI Touchpoint)

### 1. Outbound Gemini Call Inventory

All Gemini traffic flows through [GeminiClientService.cs](file:///d:/TARS/backend/Tars.Api/Services/GeminiClientService.cs) targeting `https://generativelanguage.googleapis.com/v1beta/models/{model}:{method}` using a named `HttpClient("gemini")` registered in [Program.cs](file:///d:/TARS/backend/Tars.Api/Program.cs#L43) with `Timeout = Timeout.InfiniteTimeSpan` (per-request timeouts are enforced via linked `CancellationTokenSource`s).

| Touchpoint & Method | Caller(s) | Gemini Endpoint | Primary Model + Fallback Chain (default `appsettings.json`) | Exact `generationConfig` / Request Payload | Media / Binary Attachments | Retry & Fallback Behaviour (Worst-Case HTTP Calls) |
|---|---|---|---|---|---|---|
| **1. BRD Chunk Embedding**<br>`EmbedDocumentsAsync` -> `BatchEmbedAsync` | `RagDocumentService.IndexAsync` (via `ModulesController.UploadBrd`) | `:batchEmbedContents` | `Gemini:EmbeddingModel` (`gemini-embedding-001`)<br>**No model fallback** (falls back to local `MockEmbed`) | N/A (embedding API). Payload per batch of ≤100 chunks:<br>`taskType: "RETRIEVAL_DOCUMENT"`<br>`outputDimensionality: 768` (`Gemini:EmbeddingDimensions`) | None | `busyAttempts = 4`, `waitUntil = now + 150s` (`DocumentEmbedWaitBudgetSeconds`), `RequestTimeoutSeconds = 90s`. On 429/503 retries up to **4 attempts/batch** waiting `retryDelay + 1s` (clamped `1..60s`) or `10s`. Immediate abort + 15-min park on 429 `PerDay`. |
| **2. Ticket Query Embedding**<br>`EmbedQueryAsync` -> `BatchEmbedAsync` | `RagDocumentService.RetrieveAsync` (via `TicketWorkflowService.InitialTriageAsync`) | `:batchEmbedContents` | `Gemini:EmbeddingModel` (`gemini-embedding-001`)<br>**No model fallback** (falls back to `MockEmbed`) | `taskType: "RETRIEVAL_QUERY"`<br>`outputDimensionality: 768` (skipped if `IsMock` or `storedDimensions == 256`) | None | `busyAttempts = 2`, `waitUntil = null`, `RequestTimeoutSeconds = 90s`. On 429/503 retries once after `RetryDelaySeconds` (`10s`) = **max 2 attempts**. |
| **3. Help Assistant Query Embedding**<br>`EmbedQueriesAsync` -> `BatchEmbedAsync` | `KnowledgeService.AskAsync` (via `KnowledgeController.Ask` & `AskStream`) | `:batchEmbedContents` | `Gemini:EmbeddingModel` (`gemini-embedding-001`)<br>**No model fallback** (falls back to `MockEmbed`) | Same as above, sending **1 or 2 query texts** in a single batch (current question + optional `"{lastUser}\n{question}"`) | None | `busyAttempts = 2`, `RequestTimeoutSeconds = 90s` (**uses raw request `ct`, NOT `AnswerTimeoutSeconds`**). Max **2 attempts** (up to `190s` worst-case wait before falling back to `MockEmbed`). |
| **4. Multimodal Issue Triage**<br>`TriageAsync` -> `GenerateJsonAsync` | `TicketWorkflowService.InitialTriageAsync` (via `SupportTriageWorker`) | `:generateContent` | `TriageModel` (`gemini-3.8-flash`) -> `FallbackModels` (`gemini-3.6-flash`, `gemini-3.5-flash-lite`) | `responseMimeType: "application/json"`<br>`temperature: 0.1`<br>**`maxOutputTokens`: MISSING**<br>**`thinkingConfig` / `thinkingBudget`: MISSING** | Optional `UserScreenshotPath` (PNG/JPEG, **≤10 MB raw**, no resize) as base64 `inlineData` | `fastFallback = false`: `retryBusy = true`, `busyAttempts = 2` (`10s` wait on 429/503), `90s` timeout/attempt. **Up to 2 attempts × 3 models = 6 full multimodal sends** per triage (plus another up to 6 on manual `/rerun`). |
| **5. Developer Reply Classification**<br>`ClassifyReplyAsync` -> `GenerateJsonAsync` | `TicketWorkflowService.HandleDevReplyAsync` (via `EmailPollingWorker` or `TicketsController.SimulateDevReply`) | `:generateContent` | `EmailClassifierModel` (`gemini-3.5-flash-lite`) -> `FallbackModels` (deduplicated by `Usable()` to `gemini-3.5-flash-lite`, `gemini-3.6-flash`) | `responseMimeType: "application/json"`<br>`temperature: 0.1`<br>**`maxOutputTokens`: MISSING**<br>**`thinkingConfig` / `thinkingBudget`: MISSING** | None | `fastFallback = false`: up to **2 attempts × 2 distinct models = 4 full sends** (`90s` timeout/attempt, `10s` busy retry delay). Falls back to `MockClassify` regexes. |
| **6. BRD Scanned/Garbled Page OCR**<br>`OcrPdfPagesAsync` | `BrdDocumentReader.OcrAsync` (via `BrdDocumentReader.ReadPdfAsync`) | `:generateContent` | `OcrModel` (empty -> `EmailClassifierModel`: `gemini-3.5-flash-lite`) -> `FallbackModels` (deduplicated: `gemini-3.5-flash-lite`, `gemini-3.6-flash`) | `responseMimeType: "application/json"`<br>**`temperature`: OMITTED** (uses Gemini default)<br>**`maxOutputTokens`: MISSING**<br>**`thinkingConfig` / `thinkingBudget`: MISSING** | Mini-PDF (`application/pdf`), up to `OcrPagesPerRequest = 4` pages/call; split recursively if `> 15 MB` (`OcrMaxBatchBytes`); upload hard-capped at `MaxOcrPagesPerUpload = 40` pages | Per call: `retryBusy = true`, `busyAttempts = 2`, 2 models = **4 attempts/batch**. On batch failure (`batch.Count > 1`), `BrdDocumentReader.OcrAsync` retries **every page individually** (`4 × 4 = 16` more attempts -> **20 attempts per 4-page batch**, up to **200 HTTP attempts** for a 40-page scanned PDF). |
| **7a. Help Assistant (Non-Streaming)**<br>`AnswerFromDocumentsAsync` -> `GenerateJsonAsync` | `KnowledgeService.AskAsync` (via `POST /api/hrms/knowledge/ask`) | `:generateContent` | `Knowledge:AnswerModel` (empty -> `EmailClassifierModel`) -> lite-sorted `FallbackModels` -> `TriageModel` (`gemini-3.5-flash-lite` -> `gemini-3.6-flash` -> `gemini-3.8-flash`) | `responseMimeType: "application/json"`<br>`temperature: 0.1`<br>**`maxOutputTokens`: MISSING**<br>**`thinkingConfig` / `thinkingBudget`: MISSING** | None | `fastFallback = true`: `retryBusy = false` (no retry on 429/503), `ChatModelTimeoutSeconds = 10s` per model, bounded by `Knowledge:AnswerTimeoutSeconds = 25s` overall. **Up to 3 full sends** (1 per distinct model). |
| **7b. Help Assistant (Streaming SSE)**<br>`AnswerFromDocumentsAsync` -> `StreamJsonAsync` | `KnowledgeService.AskAsync` (via `POST /api/hrms/knowledge/ask/stream`) | `:streamGenerateContent?alt=sse` | Same ordered 3-model chain (`gemini-3.5-flash-lite` -> `gemini-3.6-flash` -> `gemini-3.8-flash`) | `responseMimeType: "application/json"`<br>`temperature: 0.1`<br>**`maxOutputTokens`: MISSING**<br>**`thinkingConfig` / `thinkingBudget`: MISSING** | None | No busy retry; `ChatModelTimeoutSeconds = 10s` applies **only until the first non-thought text token**, after which `budget` (`25s`) governs. If a model fails mid-stream after writing partial text, emits `GuidePartial(Restart: true)` -> SSE `reset` and **re-sends the full prompt to the next model** (up to **3 sends**). |

> **Critical Config Finding:** Neither `maxOutputTokens` nor `thinkingConfig` (`thinkingBudget` / `thinkingLevel`) is set in **any** `generationConfig` object in `GeminiClientService.cs`. Because `GeminiClientService` targets Gemini 3.x models (`gemini-3.8-flash`, `gemini-3.6-flash`, `gemini-3.5-flash-lite`) and explicitly filters out `"thought": true` parts (lines 400, 527, 598), thinking tokens are generated by default with no upper bound on output or reasoning budget.

---

### 2. Exact Prompt Size & Token Calculation (Static vs. Dynamic)

Token estimates below use `chars / 4` for English/JSON text. (Image/PDF binary token costs vary by Gemini's server-side resolution/page tokenization and are noted separately.)

#### A. Static Prompt Sizes (Measured from `GeminiClientService.cs`)

| Call | Method / Template | Exact Static Characters (excluding `{{...}}`) | Estimated Static Tokens (`chars / 4`) | Static Prefix Before First `{{...}}` |
|---|---|---|---|---|
| **Triage** | `BuildTriagePrompt` (lines 144–229) | **6,760 chars** | **~1,690 tokens** | **605 chars (~152 tokens)** before `{{screenshot}}` |
| **Reply Classifier** | `ClassifyReplyAsync` (lines 315–323) | **356 chars** | **~89 tokens** | 341 chars (~85 tokens) before `{{replyText}}` |
| **BRD OCR** | `OcrInstructions` (736 chars) + `OcrPdfPagesAsync` template (lines 344–364) | **958 chars** | **~240 tokens** | N/A (`inlineData` PDF part precedes text part) |
| **Help Assistant** | `AnswerFromDocumentsAsync` (lines 422–480) | **4,486 chars** | **~1,122 tokens** | **4,399 chars (~1,100 tokens)** before `{{conversation}}` |

#### B. Dynamic Payload Breakdown & Code-Enforced Caps

1. **`BuildTriagePrompt` (`GeminiClientService.cs` lines 118–230) + `HrmsIssuesController.Submit`:**
   - `screenshot`: `"attached (the image after this prompt)"` or `"none"` + optional PNG/JPEG `inlineData` up to **10 MB raw** (`MaxScreenshotBytes = 10 * 1024 * 1024` in `HrmsIssuesController.cs:17`). **Not downscaled.**
   - `startRoute` & `targetNote`: `ProjectModule.RoutePattern` (≤300 chars) or `HrmsIssueDto.RoutePath` (≤500 chars) + module name (≤200 chars).
   - `t.ModulesOverview` (`TicketWorkflowService.cs:84`): `"- {ModuleName}: {ConcreteRoute}"` for **every module in the project** — **NO count cap**!
   - `t.ModuleName` (≤200), `t.RoutePath` (≤500), `t.PageUrl` (≤1,000), `t.ReporterRole` (≤100), `supportService` (~50–100 chars).
   - `where` (`DescribeContext` -> `PageContextDto.Sanitized()` in `Dtos.cs:211–224`): `ScreenTitle` ≤200 + `Breadcrumb` (≤10 × 100 = 1,000) + `Dialogs` (≤5 × [200+150+500+100] ≈ 4,750) = **≤ ~6,100 chars**.
   - `t.Description`: `[StringLength(8000)]` -> **up to 8,000 chars**, **inserted verbatim** (not truncated in `BuildTriagePrompt`).
   - `console`: `HrmsIssuesController.cs:62` keeps `TakeLast(50)` truncated to `2,000` chars in DB; `BuildTriagePrompt` line 128 truncates each to **200 chars** -> `50 × ~203` = **≤ ~10,150 chars (~2,538 tokens)**.
   - `calls`: `HrmsIssuesController.cs:65` keeps `TakeLast(10)`; `BuildTriagePrompt` line 126–127 truncates `responsePreview` to **120 chars**, **but does NOT truncate `method` or `url`** (`RecentApiCallDto.Url` has no `[StringLength]`!).
   - `journey` (`JourneyAnalyzer.Describe(t)`): takes `TakeLast(40)` from `UserJourneyJson` (`JourneyEventDto.Sanitize` caps list at `60` events and caps fields: `At` 40, `Route` 500, `Label` 200, `Selector` 400, `Value` 200, `Method` 10, `Url` 1,000, `Dialog` 200). A single worst-case event formats to **~1,550 chars** (`api` event with 1,000-char URL) or `click` event (**~1,550 chars** with selector+label+value+dialog+route) -> `40 × 1,550` = **≤ ~62,000 chars (~15,500 tokens)**!
   - `replay` (`JourneyAnalyzer.ReplaySteps(t)`): max `7` `ReproStep`s serialized to JSON -> up to **~3,500 chars (~875 tokens)**.
   - `failedWrite`: 1 call (`Method` + **uncapped `Url`** + `Status` + `Control` ≤400 chars).
   - `excerpts` (`RagDocumentService.RetrieveAsync(..., topK: 5)`): 5 chunks. Each chunk from `BrdChunker` targets `≤ 800` chars + citation header `[DocumentName(≤255) · SectionTitle(≤255) · p. X–Y]\n` (~530 chars max, ~80 chars typical) -> **~4,400 chars typical / ~6,650 chars max**.

2. **`AnswerFromDocumentsAsync` (`GeminiClientService.cs` lines 413–480) + `KnowledgeService.AskAsync`:**
   - `conversation` (`history`): `KnowledgeService.cs:27` slices `.TakeLast(6)`; `GeminiClientService.cs:418` truncates each turn with `Trunc(h.Text, 600)` -> `6 × 614` = **≤ ~3,684 chars (~921 tokens)**.
   - `question`: `[StringLength(1000, MinimumLength = 3)]` -> **≤ 1,000 chars (~250 tokens)** (typo-corrected `asked`).
   - `documentList`: `"D{i}. {FileName} (module: {ModuleName})"` for **every distinct `(ModuleId, ModuleName, DocumentName)` in the project** — **NO count cap**!
   - `numbered` (`excerpts`): `TopK` (`8`) chunks + `WithSectionFamily` expansion (up to `+6` sibling chunks = **max 14 chunks**). Each chunk ≤800 chars (`BrdChunker`) + `(ModuleName · DocumentName · SectionTitle · p. X–Y)\n` (~100 chars typical / ~730 chars max) -> **~7,200 chars typical / ~21,420 chars max**.

3. **`ClassifyReplyAsync` (`GeminiClientService.cs` lines 309–331):**
   - `replyText`: From `TicketsController.SimulateDevReply` (`[StringLength(4000)]`) OR **completely uncapped** from `EmailPollingWorker` -> `EmailService.PollUnreadAsync` (`StripQuoted(text)`). If an email omits standard quote prefixes, the entire email body (including large pasted logs/HTML text) is sent verbatim!

4. **`OcrPdfPagesAsync` (`GeminiClientService.cs` lines 356–396):**
   - Mini-PDF (`inlineData` `application/pdf`): up to `4` pages (`OcrPagesPerRequest`), capped at **15 MB** (`OcrMaxBatchBytes`). Note Gemini bills PDF inputs per page (typically ~258 tokens/page as rendered image/document tokens plus extracted text/layout) + **240 static prompt tokens**.

5. **`EmbedDocumentsAsync` / `EmbedQueryAsync` / `EmbedQueriesAsync` (`GeminiClientService.cs` lines 24–86):**
   - **Document chunk:** `Embeddable(section, text)` = `[{SectionTitle (≤255)}]\n{ChunkText (~800)}` = **~800–1,055 chars (~200–265 tokens/chunk)**, up to **100 chunks per HTTP batch** (`~20,000–26,500 tokens/batch`).
   - **Triage query:** `"{ModuleName}\n{Description}"` = `≤200 + 8,000` = **≤ 8,200 chars (~2,050 tokens)**.
   - **Help Assistant query:** 1 or 2 texts: `asked` (≤1,000 chars) + optional `"{lastUser (≤2,000)}\n{question (≤1,000)}"` = **≤ 4,000 chars (~1,000 tokens)** total across both items.

#### C. Token Budget Table (Per Call — Excluding Unbounded Thinking Tokens)

| AI Call | Min Input Tokens | Typical Input Tokens | Worst-Case Input Tokens (Code Caps) | Typical Output Tokens (Visible JSON) | Worst-Case Output Tokens |
|---|---|---|---|---|---|
| **`EmbedDocumentsAsync`** *(per chunk)* | ~100 | ~210 | ~270 *(+ ~1,000 if unchunked/legacy)* | 0 *(returns float[768])* | 0 |
| **`EmbedQueryAsync`** *(Triage)* | ~5 | ~40 | **~2,050** *(8,000-char desc + 200 module)* | 0 | 0 |
| **`EmbedQueriesAsync`** *(Knowledge)* | ~3 | ~25 | **~1,000** *(2 texts: 1,000 + 3,000 chars)* | 0 | 0 |
| **`TriageAsync`** *(text only)* | ~1,750 | ~4,000 | **~28,000+** *(uncapped `ModulesOverview` / `RecentApiCall.Url` + 62k `UserJourney` + 10k console + 8k desc + 6.6k BRD)* | ~150–300 | **Unbounded** *(no `maxOutputTokens` or `thinkingConfig`)* |
| **`TriageAsync`** *(+ Screenshot)* | ~2,000 | ~4,800–5,600 *(with ~258–1,548 image tokens)* | **~28,000+ text + up to 10 MB PNG/JPEG image tiles** | ~150–300 | **Unbounded** |
| **`ClassifyReplyAsync`** | ~92 | ~150 | **Unbounded via IMAP** *(4,000 chars = ~1,089 tokens via UI)* | ~10 | **Unbounded** *(no `thinkingConfig` on Flash-Lite)* |
| **`OcrPdfPagesAsync`** *(4-page batch)* | ~240 + 1 page | ~240 + 4 PDF pages | ~240 + 15 MB 4-page PDF | ~400–1,500 | **Unbounded** *(dense multi-page tables + thinking)* |
| **`AnswerFromDocumentsAsync`** *(/ask & /ask/stream)* | ~1,400 | ~3,000–3,800 | **~7,900+** *(1,122 static + 921 history + 250 question + 5,355 14-chunk excerpts + uncapped `documentList`)* | ~80–250 | **Unbounded** *(10 steps + answer + thinking)* |

#### D. Worst-Case Token Blow-Up Risks Found
1. **`UserJourneyJson` -> `JourneyAnalyzer.Describe` (`JourneyAnalyzer.cs:203–220`):** Keeps 40 events where each event allows `Url ≤ 1,000`, `Selector ≤ 400`, `Route ≤ 500`, `Label ≤ 200`, `Value ≤ 200`, `Dialog ≤ 200` (~62 KB = **~15,500 tokens** in one prompt).
2. **Uncapped `RecentApiCallDto.Url` (`Dtos.cs:120–129`):** Neither `HrmsIssuesController.Submit` nor `BuildTriagePrompt` truncates `Url`. A single call with a 10 KB query string passes verbatim into `calls`, `journey`, and `failedWrite`.
3. **Uncapped `ModulesOverview` & `documentList`:** Projects with dozens/hundreds of modules or documents inject unbounded lists into every `BuildTriagePrompt` and `AnswerFromDocumentsAsync` call.
4. **Uncapped `UserScreenshotPath` Resolution:** `HrmsIssuesController.SaveScreenshotAsync` accepts up to **10 MB** PNG/JPEG and `GeminiClientService.GenerateJsonAsync` sends raw bytes directly without resizing/downsampling.
5. **Uncapped IMAP `replyText` (`EmailService.cs:150–151` -> `ClassifyReplyAsync`):** Emails without standard quote markers are sent in full with zero length cap.
6. **6× Triage Multiplier + Unbounded Thinking Tokens:** Because `TriageAsync` retries 429/503 once per model across 3 models (up to 6 full multimodal sends) and omits `thinkingConfig` and `maxOutputTokens`, a single busy/failing ticket can consume 6× worst-case input tokens plus unrestricted hidden `thoughtsTokenCount`.

---

### 3. Token Telemetry & Caching Audit

#### Token Telemetry (`usageMetadata`)
- **Status: Completely discarded across the entire application.**
- In `GeminiClientService.cs`:
  - `PostWithRetryAsync` (line 666) parses `JsonNode.Parse(txt)!` and returns it, but `GenerateJsonAsync` (lines 526–529), `OcrPdfPagesAsync` (lines 379–383), and `ResponseText` (lines 398–401) read **only** `json["candidates"][0]["content"]["parts"]`.
  - `StreamJsonAsync` (lines 596–605) parses each SSE `data:` frame, reads **only** `chunk["candidates"][0]["content"]["parts"]`, and discards `chunk["usageMetadata"]` on the final frame.
  - Neither `promptTokenCount`, `candidatesTokenCount`, `thoughtsTokenCount`, `cachedContentTokenCount`, nor `totalTokenCount` is extracted, logged via `ILogger`, or stored in `dbo.SupportTickets`, `dbo.VerificationRuns`, `dbo.KnowledgeQueries`, or `dbo.BrdUploads`.

#### Implicit Context Caching Eligibility
- **No explicit Gemini `cachedContents` API is used** (`GeminiClientService` uses only `:generateContent`, `:streamGenerateContent`, `:batchEmbedContents`).
- **Implicit Context Caching Evaluation:**
  1. **`BuildTriagePrompt` — BROKEN for prefix caching:**
     - Although the static prompt text totals **6,760 chars (~1,690 tokens)**, line 153 injects **`{{screenshot}}`** after only **605 characters (~152 tokens)**!
     - It also injects `{{startRoute}}` at line 176 (~2,870 chars) and `{{targetNote}}` at line 193 (~4,500 chars) inside the instruction body.
     - Because implicit context caching requires an identical leading token prefix (typically ≥1,024 tokens for Flash models), every ticket diverges at token ~152 whenever `screenshot` changes (`"attached..."` vs `"none"`) or `startRoute`/`targetNote` differs.
  2. **`AnswerFromDocumentsAsync` — PARTIALLY ELIGIBLE (~1,100 tokens static prefix):**
     - All dynamic variables (`{{conversation}}`, `{{question}}`, `{{documentList}}`, `{{numbered}}`) sit at the **bottom** (lines 470–479), leaving a **100% static leading prefix of 4,399 chars (~1,100 tokens)**.
     - On models whose implicit cache threshold is 1,024 tokens (e.g. Flash / Flash-Lite tiers), this static instruction prefix is right above the threshold. However: (a) `{{conversation}}` and `{{question}}` appear *before* `{{documentList}}`, so even the project's document catalog cannot be cached across queries, and (b) fallback switching across models fragments any per-model cache.
  3. **`ClassifyReplyAsync` (~89 static tokens) & `OcrPdfPagesAsync` (~240 static tokens, with unique `inlineData` PDF placed *before* text):** Too short / dynamic-first to benefit from implicit caching.

---

## Section 2: Vector & Retrieval ("Vector DB") Flow

### 1. Architecture & Storage Schema

TARS does **not** use an external vector database or SQL Server `VECTOR` column. Embeddings are stored as JSON text strings inside SQL Server (`dbo.ModuleDocChunks`) and scored in C# via brute-force cosine similarity.

- **Tables (`database/schema.sql`):**
  - `dbo.ProjectModules` (lines 49–60): stores module metadata + aggregated totals (`ModuleId` PK, `ProjectId` FK cascade, `ModuleName`, `RoutePattern`, `BrdFileName`, `ChunkCount`, `UploadedAt`, `BrdPageCount`, `BrdOcrPages`). Index: `IX_ProjectModules_Project (ProjectId)`.
  - `dbo.ModuleDocChunks` (lines 62–73): stores text + vectors:
    - `ChunkId INT IDENTITY(1,1)` PK (`PK_ModuleDocChunks`)
    - `ModuleId INT NOT NULL` FK -> `dbo.ProjectModules(ModuleId) ON DELETE CASCADE`
    - `ChunkIndex INT NOT NULL`
    - `SectionTitle NVARCHAR(255) NULL`
    - `ChunkText NVARCHAR(MAX) NOT NULL`
    - `EmbeddingJson NVARCHAR(MAX) NOT NULL` — serialized `float[]` JSON array
    - `StartPage INT NULL`, `EndPage INT NULL`
    - `DocumentName NVARCHAR(255) NULL`
    - Indexes: `IX_ModuleDocChunks_Module (ModuleId)` and `IX_ModuleDocChunks_Document (ModuleId, DocumentName)`.
  - `dbo.ModuleDocumentFiles` (lines 256–267): stores raw uploaded bytes (`VARBINARY(MAX)`) + `Sha256 CHAR(64)` with `UQ_ModuleDocumentFiles_Module_File (ModuleId, FileName)`.
  - `dbo.BrdUploads` (lines 222–239): tracks `Indexed` / `Failed` history, `EmbeddingMode` (`gemini` | `mock`), page/OCR/skipped counts, and `WarningsJson`.
- **Concurrency Locking (`ModuleRepository.cs` lines 80–81):**
  - `ReplaceDocumentAsync` and `RemoveDocumentAsync` execute `SELECT 1 FROM dbo.ProjectModules WITH (UPDLOCK, HOLDLOCK) WHERE ModuleId=@moduleId` inside `BeginTransaction()` to serialize concurrent document writes per module.
- **Stored Vector Serialization & Byte Sizes:**
  - `RagDocumentService.cs:40` serializes vectors via `JsonSerializer.Serialize(float[])` (shortest round-trip IEEE-754 decimal format, e.g., `[-0.0142819,0.0389102,...]`).
  - **768-d Gemini Vector (`gemini-embedding-001`):** Dense 768 floats averaging ~10–11.5 chars per dimension (including `-` and `,`) = **~8,200–9,200 chars** (`~8,500` chars typical). Stored in `NVARCHAR(MAX)` (UTF-16, 2 bytes/char) = **~16.4–18.4 KB (~17 KB typical)** per row (~5.5× larger than raw `768 × 4 = 3,072` bytes binary `float32`). Exceeding 8,060 bytes pushes row/LOB storage off-row in SQL Server.
  - **256-d Mock Vector (`MockEmbed`):** Sparse 256-element L2-normalized vector. Unhit buckets serialize as `0,` (2 chars); ~50–80 hit buckets (for an 800-char chunk) serialize as `0.1118034,` (~10–11 chars).
    - Minimum: `513` chars (**1,026 bytes** UTF-16).
    - Typical (~65 non-zero buckets): `~1,100` chars (**~2.2 KB** UTF-16).
    - Maximum (all 256 buckets hit): `~2,800` chars (**~5.6 KB** UTF-16).

---

### 2. Write Path (Chunking -> Embedding -> Storage)

Trace: `ModulesController.UploadBrd` -> `RagDocumentService.IndexAsync` -> `BrdDocumentReader.ReadAsync` -> `BrdChunker.Chunk` -> `GeminiClientService.EmbedDocumentsAsync` -> `ModuleRepository.ReplaceDocumentAsync` -> `DocumentFileRepository.SaveAsync` -> `BrdUploadRepository.AddIndexedAsync`.

1. **Upload Validation (`ModulesController.cs:68–81`, `BrdFileType.cs`):**
   - HTTP limit `[RequestSizeLimit(30_000_000)]` (client `BrdDropzoneComponent` caps at 25 MB); `fileName.Length <= 255`; extension in `[".pdf", ".docx", ".md", ".txt"]`; `BrdFileType.EnsureSignature` checks magic bytes (`%PDF-`, `PK\x03\x04`, UTF-16 BOM / no NUL).
2. **Parsing & Normalization (`BrdDocumentReader.cs`, `TextNormalizer.cs`):**
   - Extracts section-tagged `BrdBlock(Page, Section, Text)` records (PDFs use `PdfPig` + `TextQualityAnalyzer` + Gemini OCR up to 40 pages; DOCX uses OpenXML; MD/TXT enforce strict UTF-8/UTF-16). `SectionPath` builds `"Parent › Child"` sub-heading titles. `TextNormalizer.Normalize` applies Unicode `FormC` (preserving ZWNJ/ZWJ).
3. **Section-Aware Sliding-Window Chunking (`BrdChunker.cs` & `TextBoundaries.cs`):**
   - `DefaultTargetChars = 800`, `DefaultOverlapChars = 120` (requires `overlapChars * 2 < targetChars`).
   - Consecutive `BrdBlock`s sharing the same `Section` are joined with `"\n\n"` while tracking `(Offset, Page)` in `pageStarts` — **a chunk never crosses a section heading**.
   - Inside `ChunkRun`: `minLength = 400`, `maxEnd = start + 800`. `TextBoundaries.FindBreak` scans backwards from `maxEnd` to `minEnd` picking in priority order:
     1. Paragraph break (`\n\n`)
     2. Sentence ender (`.!?।॥…。؟۔` + optional closer) followed by whitespace
     3. Line break (`\n`)
     4. Any whitespace
     5. UAX #29 grapheme cluster boundary (`SnapBackToGrapheme`)
   - Overlap start (`NextChunkStart`) steps back `120` chars (`end - 120`), snapping forward to the next word start (or grapheme cluster).
   - `StartPage` and `EndPage` are assigned by binary search (`PageAt`) at `start` and `end - 1`.
4. **Incremental Embedding Reuse on Re-Upload (`RagDocumentService.cs:28–40`):**
   - Loads existing chunks for `moduleId`, filters to `DocumentName == fileName` (case-insensitive) AND **`k.EmbeddingJson.Length > 4000`** (proxy identifying dense 768-d Gemini embeddings rather than ≤2,800-char 256-d mock vectors).
   - Builds a dictionary keyed by `(SectionTitle, ChunkText)` (where `SectionTitle` is truncated to 255 chars).
   - Chunks matching an existing `(SectionTitle, ChunkText)` reuse the stored `EmbeddingJson` without calling Gemini. Only `missing` chunks are embedded via `EmbedDocumentsAsync`, formatted as `Embeddable(c.Section, c.Text)` = `$"[{c.Section}]\n{c.Text}"` (or `c.Text` if section is null/whitespace).
   - *Edge Case:* If `missing.Count > 0` and Gemini fails mid-upload (falling back to mock), new/edited chunks receive 256-d mock vectors while unchanged reused chunks keep 768-d Gemini vectors — producing mixed dimensions inside a single document!
5. **Embedding Batching & Retry Math (`GeminiClientService.cs:24–86`):**
   - Splits `missing` into HTTP batches of `100` (`texts.Chunk(100)`).
   - Sends `POST models/gemini-embedding-001:batchEmbedContents` with `taskType: "RETRIEVAL_DOCUMENT"` and `outputDimensionality: 768`.
   - Allocates a shared `DocumentEmbedWaitBudgetSeconds = 150s` deadline across all batches; allows `DocumentEmbedAttempts = 4` attempts per batch (`1` + up to `3` retries on 429/503 waiting `RetryDelay(body)` = `retryDelay + 1s` clamped to `1..60s`, or `10s` default) as long as the next wait stays within the 150s deadline. Any 429 `"PerDay"` response immediately parks `gemini-embedding-001` for `15 min` (`ExhaustedUntil`) and falls back to `MockEmbed`.
6. **Exact `MockEmbed` Algorithm (`GeminiClientService.cs:707–726`):**
   - Vector size `MockDimensions = 256`.
   - `Stems(text)`: matches `[a-z0-9]+` on lowercased text, drops tokens `< 3` chars or in the 28-word `Stop` set (`the, and, for, with, ...`), truncates each remaining token to **4 chars** (`w[..4]`).
   - Hashes each stem with 32-bit **FNV-1a** (`h = 2166136261`, `h ^= ch; h *= 16777619`) and increments `v[h % 256] += 1f`.
   - Applies L2 normalization: divides every bucket by `sqrt(sum(v[i]^2))`.
7. **Storage Persistence (`ModulesController.cs:85–92`, `RagDocumentService.cs:54–56`):**
   - **Transaction 1 (`ModuleRepository.ReplaceDocumentAsync`):** Locks `ProjectModules` row (`UPDLOCK, HOLDLOCK`), deletes `ModuleDocChunks` for `(moduleId, fileName)`, bulk-inserts new rows, recalculates `ProjectModules` totals (`BrdFileName`, `ChunkCount`, `UploadedAt`, `BrdPageCount`, `BrdOcrPages`).
   - **Transaction 2 (`DocumentFileRepository.SaveAsync`):** Deletes + inserts original binary + SHA-256 into `ModuleDocumentFiles`.
   - **Statement 3 (`BrdUploadRepository.AddIndexedAsync`):** Appends audit row to `BrdUploads` (logs warning and continues if write fails).

---

### 3. Read Path (Query -> Vector Math -> Ranking -> Selection)

| Stage | Triage Retrieval (`RagDocumentService.RetrieveAsync`) | Help Assistant (`KnowledgeService.AskAsync`) |
|---|---|---|
| **SQL Query Executed on Every Request** | `ModuleRepository.GetChunksAsync(moduleId)`:<br>`SELECT * FROM dbo.ModuleDocChunks WHERE ModuleId=@moduleId ORDER BY DocumentName, ChunkIndex` | `ModuleRepository.GetProjectChunksAsync(projectId)`:<br>`SELECT d.ChunkId, d.ModuleId, m.ModuleName, d.SectionTitle, d.ChunkText, d.EmbeddingJson, d.StartPage, d.EndPage, d.DocumentName FROM dbo.ModuleDocChunks d JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId WHERE m.ProjectId = @projectId ORDER BY d.ModuleId, d.DocumentName, d.ChunkIndex` |
| **JSON Deserialization** | `chunks.Select(c => JsonSerializer.Deserialize<float[]>(c.EmbeddingJson) ?? []).ToList()` on **every call** | `chunks.Select(c => JsonSerializer.Deserialize<float[]>(c.EmbeddingJson) ?? []).ToList()` on **every call** |
| **Pre-Embedding Query Transforms** | 1. `TextNormalizer.Normalize($"{t.ModuleName}\n{t.Description}")`<br>2. `QuerySpelling.Correct(text, vocab)` using module `SectionTitle + ChunkText` vocab (OSA distance ≤1 for len 5–8, ≤2 for len >8) | 1. `TextNormalizer.Normalize(dto.Question)`<br>2. `QuerySpelling.Correct(question, vocab)` using **project-wide** `ModuleName + SectionTitle + ChunkText` vocab<br>3. Dual-query check: if `history` has a prior user turn AND `!namesModule` (`TitleTerms(asked)` doesn't intersect project module names), builds second query `QuerySpelling.Correct($"{lastUser}\n{question}", vocab)` |
| **Mixed Vector Dimensions Handling** | Finds distinct `v.Length > 0`; calls `gemini.EmbedQueryAsync(search, dims, ct)` per dimension (`256` -> `MockEmbed` locally; `768` -> Gemini `RETRIEVAL_QUERY`). If Gemini fails and returns `256-d` while chunks are `768-d`, adds `queries[256] = MockEmbed(search)` and **re-embeds every mismatched chunk in RAM** via `MockEmbed(Embeddable(SectionTitle, ChunkText))`. | Same per-dimension loop via `gemini.EmbedQueriesAsync(searchTexts, dims, ct)`. On Gemini query failure, builds `queries[256]` for all search texts and **re-embeds every non-256 chunk in RAM** via `MockEmbed($"[{SectionTitle}]\n{ChunkText}")`. |
| **Cosine Similarity** | `GeminiClientService.Cosine(q, v)`: $\frac{\sum a_i b_i}{\sqrt{\sum a_i^2}\sqrt{\sum b_i^2}}$ | Same `GeminiClientService.Cosine(q, v)`. Evaluates `q[0]` (standalone) and optionally `q[1]` (follow-up). |
| **Scaled Margin Formula** | `gate = dims == 256 ? MinScoreMock (0.12) : MinScore (0.55)`<br>`Scaled(cos) = (cos - gate) / Math.Max(0.05, 1 - gate)` | Same `Scaled(cos)`.<br>Follow-up rule: if `Scaled(cos(q[1], v)) - FollowUpPenalty (0.05) > Scaled(cos(q[0], v))`, adopts follow-up score minus `0.05`. |
| **Boosts & Bonuses** | None (`Score = Scaled(cos)`). | 1. `boost = (chunk.ModuleId == current?.ModuleId) ? CurrentModuleBoost (0.05) : 0`<br>2. `titleBonus`: $\text{TitleMatchWeight }(0.08) \times \frac{\sum_{w \in Q \cap T} \text{IDF}(w)}{\sum_{w \in Q} \text{IDF}(w)}$, where $Q$/$T$ are 5-char truncated words (len ≥3, minus 34 `TitleStopWords`) and $\text{IDF}(w) = \ln(\frac{|Titles|+1}{\text{df}(w)+0.5})$ over distinct `(DocumentName, SectionTitle)` pairs. |
| **Out-of-Scope Gate** | **No gate** — always returns Top-`5` chunks even if cosine similarity is negative/low (passes `(no BRD/PRD uploaded for this module)` only if 0 chunks exist). | **`Gated = margin + boost`** *(TitleBonus is explicitly excluded from `Gated`; `CurrentModuleBoost` IS included in `Gated`)*.<br>Rejects with `OutOfScopeMessage` (no LLM call) if `max(Gated) < 0` (unless `LooksLikeDocumentRequest` is true). |
| **Final Ranking & Selection** | `OrderByDescending(x => x.Score).Take(5)` -> formatted as `[DocumentName · SectionTitle · p. X–Y]\n{ChunkText}`. | `Margin = margin + boost + titleBonus` -> `OrderByDescending(x => x.Margin).Take(TopK (8))`.<br>**Procedure Stitching (`WithSectionFamily`):** if ≥2 of Top-8 share the lead chunk's top-level section family (`SectionTitle.Split(" › ")[0]`) in the same `(ModuleId, DocumentName)` AND that family has `≤ 10` chunks total, appends up to **6** missing sibling chunks (**max 14 excerpts**). |

---

### 4. Performance, Memory & Scaling Analysis

Per chunk row transferred from SQL Server in `GetProjectChunksAsync`:
- `ChunkText` (`~800` chars typical) + `EmbeddingJson` (`~8,500` chars typical for 768-d Gemini) + `ModuleName`/`SectionTitle`/`DocumentName` (`~100` chars) ≈ **~9,400 `NVARCHAR` chars**.
- SQL Server `NVARCHAR` uses **2 bytes/char** (UTF-16 over TDS), so each chunk row weighs **~18.8 KB on the wire**.
- `JsonSerializer.Deserialize<float[]>` allocates a `float[768]` (**3,096 bytes** including object header/length) plus UTF-16->UTF-8 transcoding/parser buffers inside `System.Text.Json`.
- *Note:* `RagDocumentService.RetrieveAsync` scopes the query to a single `ModuleId`, whereas `KnowledgeService.AskAsync` scans **all chunks of the entire `ProjectId`** on every user chat turn.

| Total Project Chunks | SQL Wire Payload (`GetProjectChunksAsync`) | Parsed `float[]` Footprint + String Retention (Per Query) | Total `float` Parses Per Query | Estimated CPU + Memory Impact (Brute-Force Scan) |
|---|---|---|---|---|
| **500** *(~10 BRDs)* | ~9.4 MB | ~11 MB live + ~10 MB transient JSON buffers | 384,000 | ~15–40 ms CPU; manageable at low concurrency. |
| **2,000** *(~40 BRDs)* | ~37.6 MB | ~44 MB live + ~40 MB transient JSON buffers | 1,536,000 | ~60–160 ms CPU + noticeable SQL network transfer & Gen1/Gen2 GC on every chat message. |
| **5,000** *(~100 BRDs)* | ~94.0 MB | ~110 MB live + ~100 MB transient JSON buffers | 3,840,000 | ~150–400 ms CPU; combined with the 20 req/min IP rate limit, concurrent users cause heavy Gen2 GC pauses and SQL I/O saturation. |
| **20,000** *(large enterprise)* | ~376.0 MB | ~440 MB live + ~400 MB transient JSON buffers | 15,360,000 | **Multi-second latency per chat message**; ~376 MB/request over SQL wire + massive heap churn (~800 MB allocated & collected per query) risking OOM/timeouts under concurrent load. |

#### Concrete Bottlenecks in the Current Vector Flow
1. **No In-Memory Vector Cache (Despite Singleton Services):** `ModuleRepository`, `RagDocumentService`, and `KnowledgeService` are all registered as Singletons in `Program.cs`, yet every single query pulls every chunk from SQL Server and re-parses `EmbeddingJson` from scratch.
2. **Repeated Text Scanning (`QuerySpelling.Vocabulary` & `TitleBonus`):** `KnowledgeService.AskAsync` runs regex `[\p{L}\p{M}]+` across every `ModuleName`, `SectionTitle`, and `ChunkText` in the project on every chat turn (`~16M` chars at 20k chunks) just to rebuild the spell-check dictionary, plus rebuilds IDF dictionaries on every call.
3. **5.7× Storage & Wire Bloat via `EmbeddingJson`:** Storing 768 floats as `NVARCHAR(MAX)` JSON takes ~17 KB/chunk vs. `3,072` bytes as raw packed `float32` (`VARBINARY(MAX)`), pushing rows off-page into SQL LOB storage and causing heavy JSON CPU deserialization.
4. **Full `ChunkText` Transferred for Non-Matching Chunks:** `GetProjectChunksAsync` fetches `ChunkText` (`NVARCHAR(MAX)`) for 100% of rows even though only 8–14 rows ever reach the prompt.
5. **Unbounded Embedding Wait in Chat (`KnowledgeService.cs:73`):** `EmbedQueriesAsync` receives raw `ct` instead of `budget.Token` (`AnswerTimeoutSeconds = 25s`), allowing a 429 retry or slow socket to hang a chat request for up to `190s` before falling back to `MockEmbed`.
6. **Non-Atomic Document Writes (`RagDocumentService.cs:54–56`):** `ReplaceDocumentAsync` (chunks + module stats) and `DocumentFileRepository.SaveAsync` (downloadable raw bytes) run in separate transactions; a failure between them leaves indexed chunks with `HasFile = false`.
7. **Heuristic Dimension Check & Partial-Fallback Mixing (`RagDocumentService.cs:30`):** Checking `EmbeddingJson.Length > 4000` assumes >4 KB implies Gemini 768-d vectors, and a fallback mid-upload leaves mixed 768-d and 256-d chunks inside the same document.

---

## Section 3: Prioritized Fixes (Code-Specific)

### 1. Capture & Log Real Token Counts (`usageMetadata`, Including `thoughtsTokenCount`)

1. **Add token usage record & extraction in [GeminiClientService.cs](file:///d:/TARS/backend/Tars.Api/Services/GeminiClientService.cs):**
   - Define `public sealed record TokenUsage(int PromptTokens, int CandidatesTokens, int ThoughtsTokens, int CachedTokens, int TotalTokens);` parsed from `json["usageMetadata"]` (`promptTokenCount`, `candidatesTokenCount`, `thoughtsTokenCount`, `cachedContentTokenCount`, `totalTokenCount`).
   - In `GenerateJsonAsync` and `OcrPdfPagesAsync`, extract `usageMetadata` from `PostWithRetryAsync(...)` and log via `ILogger` (`model`, `prompt`, `candidates`, `thoughts`, `cached`).
   - In `StreamJsonAsync`, keep the last `chunk["usageMetadata"]` observed before EOF (Gemini emits `usageMetadata` on the final SSE frame) and return/log it alongside the response text (accumulating totals across retries/fallbacks so wasted pre-`reset` tokens are visible).
2. **Persist per-action token telemetry in [database/schema.sql](file:///d:/TARS/database/schema.sql), [KnowledgeRepository.cs](file:///d:/TARS/backend/Tars.Api/Data/KnowledgeRepository.cs), and [TicketRepository.cs](file:///d:/TARS/backend/Tars.Api/Data/TicketRepository.cs):**
   - Add `PromptTokens INT NULL`, `OutputTokens INT NULL`, `ThinkingTokens INT NULL`, `CachedTokens INT NULL`, `ModelUsed NVARCHAR(100) NULL` to `dbo.KnowledgeQueries` (and `dbo.SupportTickets` or `dbo.VerificationRuns` / `dbo.BrdUploads`).
   - Update `KnowledgeService.AskAsync` and `TicketWorkflowService.InitialTriageAsync` / `HandleDevReplyAsync` to persist the returned `TokenUsage` for cost attribution per project/module.

### 2. Eliminate Worst-Case Token Spikes & Enable Prefix Caching

1. **Enforce `thinkingConfig` and `maxOutputTokens` in `GeminiClientService.cs`:**
   - Expose `MaxOutputTokens` and per-touchpoint `ThinkingBudget` (or `ThinkingLevel`) on `GeminiOptions` (`Options.cs`).
   - In `ClassifyReplyAsync` (only needs `{"classification":"..."}`), pass `thinkingConfig: { thinkingBudget = 0 }` and `maxOutputTokens = 64` to prevent Flash-Lite from spending reasoning tokens on 3-way email classification.
   - In `StreamJsonAsync` / `GenerateJsonAsync` for `AnswerFromDocumentsAsync`, set `maxOutputTokens = 1024` and `thinkingConfig: { thinkingBudget = 0 }` (or minimal budget) to cut latency and output token spikes.
   - In `TriageAsync` and `OcrPdfPagesAsync`, set `maxOutputTokens` (e.g., `1536` for Triage, `4096` for 4-page OCR) and a bounded `thinkingBudget`.
2. **Make `BuildTriagePrompt` and `AnswerFromDocumentsAsync` Cache-Friendly:**
   - In `BuildTriagePrompt` (`GeminiClientService.cs:144–230`), remove `{{screenshot}}` (line 153), `{{startRoute}}` (line 176), and `{{targetNote}}` (line 193) from the middle of the rules block and move them into the dynamic section at line 208 (`Screenshot: ...`, `Target screen: ...`). This keeps the entire ~1,690-token static instruction prefix contiguous at index 0, clearing Gemini's 1,024-token implicit-cache minimum.
   - In `AnswerFromDocumentsAsync` (`GeminiClientService.cs:422–480`), place `{{documentList}}` directly after the static rules (before `{{conversation}}` and `{{question}}`) so project-level repeated questions can share prefix caching across the static instructions + document catalog.
3. **Clamp Unbounded Inputs & Resize Screenshots:**
   - In `BuildTriagePrompt` (`GeminiClientService.cs:126–127`), truncate `Prop(e, "url")` to `300` chars and cap `ModulesOverview` (e.g., top 30 or ≤2,000 chars); truncate `t.Description` in prompt if needed (e.g. 4,000 chars) and cap `JourneyAnalyzer.Describe` total formatted output (e.g., max `25` events and ≤`6,000` chars total, truncating `Url` to `250` chars and `Selector` to `200` chars).
   - In `ClassifyReplyAsync`, truncate `replyText` (e.g., first `2,500` chars after `StripQuoted`).
   - In `HrmsIssuesController.SaveScreenshotAsync` (or `GeminiClientService.GenerateJsonAsync`), downsample screenshots wider than `1280px` (or compress to JPEG) before encoding as `inlineData` to avoid huge multi-tile image token bills on 4K/HiDPI screens.
4. **Fix Chat Embedding Timeout (`KnowledgeService.cs:73`):**
   - Link a short timeout (e.g., `5s`) or `budget.Token` into `gemini.EmbedQueriesAsync(searchTexts, dims, ...)` so an embedding 429 retry cannot block `/api/hrms/knowledge/ask` or `/ask/stream` for `190s`.

### 3. Speed Up Vector Retrieval Without External Dependencies

1. **Add an In-Memory Project Vector & Vocabulary Cache (`VectorIndexCache` singleton):**
   - Cache per `ProjectId`:
     - Compact chunk metadata (`ChunkId`, `ModuleId`, `ModuleName`, `DocumentName`, `SectionTitle`, `StartPage`, `EndPage`)
     - Pre-parsed `float[]` vectors **pre-normalized to unit L2 norm** (turning `Cosine(q, v)` into a pure SIMD `TensorPrimitives.Dot(q, v)` with zero `Math.Sqrt` or division inside the inner loop!)
     - Pre-built `QuerySpelling.Vocabulary(...)` dictionary and `TitleBonus` IDF map (recomputed once on index/delete rather than on every chat request).
   - Invalidate cache entries deterministically inside `ModuleRepository.ReplaceDocumentAsync`, `RemoveDocumentAsync`, `DeleteAsync`, `UpdateAsync`, and `ProjectRepository.DeleteAsync`.
2. **Two-Phase Chunk Fetch & Binary Storage (`dbo.ModuleDocChunks`):**
   - When warming the cache (or if uncached), avoid transferring `ChunkText` (`NVARCHAR(MAX)`) for all chunks: fetch `ChunkText` only for the Top-K (`5` or `8–14`) winning `ChunkId`s via `SELECT ChunkId, ChunkText FROM dbo.ModuleDocChunks WHERE ChunkId IN @ids`.
   - Add an `EmbeddingBin VARBINARY(MAX) NULL` column to `dbo.ModuleDocChunks` storing raw IEEE-754 `float32` bytes via `MemoryMarshal.AsBytes(vector.AsSpan())` (3,072 bytes vs ~17 KB UTF-16 JSON), keeping `EmbeddingJson` only for backwards compatibility/migration, and replace `EmbeddingJson.Length > 4000` in `RagDocumentService.IndexAsync` with explicit vector length (`vector.Length == _o.EmbeddingDimensions`).
3. **Make Document Replacement Atomic (`RagDocumentService.IndexAsync`):**
   - Combine `ModuleRepository.ReplaceDocumentAsync` and `DocumentFileRepository.SaveAsync` into a single SQL transaction (keeping `UPDLOCK, HOLDLOCK` on `ProjectModules`) so indexed chunks and downloadable files never diverge.

