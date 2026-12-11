# Spec: BRD reading pipeline (ported from D:\Reader)

**Status:** Done 2026-11-28 (OCR approved; image descriptions deferred) · **Owner:** product owner · **Date:** 2026-11-28
**Reference:** `D:\Reader` (StorybookAgent), `docs/phase-02-ingestion.md`, `docs/phase-05c-images.md` and `src/*/Parsing`, `Text`, `Chunking`.

## 1. Problem
`backend/Tars.Api/Services/RagDocumentService.cs` reads BRDs naively, so triage retrieves weak or wrong rules:

| Today in TARS | Effect | Reader's answer |
|---|---|---|
| PDF: all words of a page joined with spaces; section = `"Page N"` | Lines, paragraphs, numbered rules and table rows run together; no headings | `PdfPageTextExtractor`: words → lines by baseline → paragraphs by vertical gap |
| Scanned / image-only PDF → no text → upload fails ("No extractable text") | Signed BRDs, scanned approvals and printed specs can't be indexed | `TextQualityAnalyzer` + `GeminiOcrService`: detect bad pages, OCR them in batches of 4 as one mini-PDF |
| Garbled text layer (unmapped glyphs, legacy Indic fonts, visual-order marks) indexed as-is | Embeddings of garbage | Same four detectors route those pages to OCR |
| `.txt`/`.md` decoded leniently | Windows-1252 files become mojibake silently | Strict UTF-8 with a clear error; `\f` = page break |
| No Unicode normalisation | Hindi/Bengali text from PDF vs query may not match | `TextNormalizer` (NFC, whitespace cleanup, keeps ZWJ/ZWNJ) |
| Sentence split = `[.!?]` + capital letter; word-count chunks | Cuts mid-rule; Indic danda `।` ignored | `TextBoundaries.FindBreak` (paragraph > sentence > line > space > grapheme) + char-based chunker with overlap |
| DOCX: every table cell is a separate "sentence" | Business-rule tables lose their row meaning | Reader's DOCX reader (nearest paragraph, page breaks) **plus** an TARS addition: one table row = one line `Col A: v1 · Col B: v2` |
| No file signature check | A renamed `.exe` reaches the parser | `DocumentKinds.HasValidSignature` (magic bytes) |
| Chunks carry no page numbers | Triage can't cite "BRD p. 4" | Chunks keep `StartPage`/`EndPage` |

## 2. Users & scenarios
- As a support admin, I upload a BRD (text PDF, scanned PDF, DOCX with rule tables, Markdown) and every page becomes searchable.
- As a developer reading a bug email, the violated BRD rule is a clean quote with its section and page.

## 3. Acceptance criteria
- **AC-1** A text PDF keeps line and paragraph breaks; headings (numbered `3.2 Leave balance`, ALL-CAPS lines, larger font) become `SectionTitle`.
- **AC-2** A scanned PDF page (no text layer, has an image) is OCR'd with Gemini; a 10-page scan costs ≤ 3 Gemini requests (4 pages per request).
- **AC-3** A page with garbled text (≥ 2% `U+FFFD`/private-use, legacy Bijoy/Kruti fonts, visual-order marks) is OCR'd instead of indexed raw.
- **AC-4** With `MockGemini=true` or no key, scanned pages are skipped with a warning, text pages still index, and the result says how many pages were skipped (no failure for a mixed PDF).
- **AC-5** DOCX tables become one line per row with header labels; headings keep driving `SectionTitle`.
- **AC-6** `.txt`/`.md` that is not valid UTF-8 is rejected with "Save the file as UTF-8 and upload again."
- **AC-7** A file whose bytes don't match its extension is rejected with 400.
- **AC-8** Chunks target ~800 characters (min ~400), end on paragraph/sentence boundaries, overlap ~120 characters, never split a grapheme, and store `StartPage`/`EndPage`; retrieval returns `[Section · p.N]` + text to triage.
- **AC-9** Upload response adds `pageCount`, `ocrPages`, `skippedPages` and the UI toast shows them.
- **AC-10** Existing indexed modules keep working without re-upload (old chunks have NULL pages).
- **AC-12** (2026-11-29, spec `knowledge-accuracy.md` AC-7) A heading-shaped PDF line is body text when the next line continues it in lowercase (a wrapping bold lede), when it sits right under a table row with no paragraph gap (a wrapped cell), or — for headings without a section number — when it starts away from the page's left text margin and is not centred (a wrapped column header). Its text stays in the chunk instead of becoming a wrong `SectionTitle`. A table row whose cells wrap onto several lines (no paragraph gap) is merged column by column into one `cell | cell` row; anything ambiguous is left line by line.
- **AC-11** (2026-11-28) Triage retrieval tolerates typos in the ticket text, like the help assistant (`specs/process-guide.md` AC-12): words of 5+ characters that never occur in the module's chunk text or section titles are corrected to the closest word that does (`Services/QuerySpelling.cs`), and the corrected text is what gets embedded. A ticket without typos retrieves exactly as before; the description triage sees is unchanged.

## 4. Ticket lifecycle impact
None.

## 5. API contract changes (`docs/sdd/API.md`)
`POST /api/modules/{moduleId}/brd` response gains `pageCount`, `ocrPages`, `skippedPages`, `warnings[]`. 400 for signature mismatch / non-UTF-8 text. `GET /api/modules/{moduleId}/chunks` items gain `startPage`, `endPage`.

## 6. Data changes (`database/schema.sql`, idempotent)
`ModuleDocChunks` + `StartPage INT NULL`, `EndPage INT NULL` (`IF COL_LENGTH ... IS NULL`). `ProjectModules` + `BrdPageCount INT NULL`, `BrdOcrPages INT NULL`. No secret columns.

## 7. UI
Modules page: upload toast shows "12 pages · 3 OCR · 41 chunks"; chunk drawer shows "p. 3–4" next to each chunk. Loading state stays the dropzone spinner (OCR can take ~10–40 s). Both themes, 375 px.

## 8. Emails & AI
**New AI touchpoint (needs approval):** Gemini OCR of bad PDF pages — makes five touchpoints (FLOW_AND_UX_PLAN §5 updated). Uses the existing key, fallback models and retry; structured JSON `{pages:[{pageIndex,text}]}` like Reader. Optional, **not in this spec unless approved:** describing images/wireframes inside BRDs (Reader's `ImageCaptioning`).

## 9. Security & safety
BRD text is data, not instructions (OCR prompt says "transcribe only"). Magic-byte check. File names never used as paths. Size limit stays 30 MB; OCR batches ≤ 15 MB, split in half when larger (Reader's rule). Per-upload OCR cap (default 40 pages) so one upload can't drain the free quota; over the cap → clear error.

## 10. Out of scope
Background/queued indexing (Reader's 202 + worker) — uploads stay synchronous because BRDs are small; revisit if OCR uploads exceed ~60 s. SQL Server `VECTOR` type. Image captioning (see §8).

## 11. Open questions / assumptions
- **Q1:** OCR as the fifth AI touchpoint — **approved** (Auto: only bad pages).
- **Q2:** Image/wireframe descriptions — **deferred** to a later spec.
- **Assumption:** OCR model = `Gemini:OcrModel` (default the existing `EmailClassifierModel`, flash-lite) with `FallbackModels`.

## 12. Verification plan
- Offline test harness (console run in scratchpad) over `docs/samples/sample-hrms-leave-brd.md`, Reader's `samples/english-sample.pdf`, `scanned-bengali.pdf`, `bengali-sample.docx`, plus a generated DOCX with a rules table: check pages, sections, chunk boundaries, OCR routing.
- Live: upload each through the Modules page; check chunks with `tars_sql_query` (`StartPage`, `SectionTitle`); one real OCR call on the scanned sample (1 request); `dotnet build`, `npm run build`, `tars-ui-check` on Modules (1366/375, light/dark).
