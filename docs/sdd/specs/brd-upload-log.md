# Spec: BRD/PRD upload log

**Status:** Approved (owner GO, 2026-11-28) · **Owner:** TARS team · **Date:** 2026-11-28

## 1. Problem
Modules & BRDs shows only each module's current document. Re-uploads overwrite it and failed uploads leave no trace, so nobody can see which documents were uploaded, when, whether an upload failed and why, or whether a document was indexed with mock embeddings (weaker retrieval).

## 2. Users & scenarios
- As an **admin**, I want a list of every BRD/PRD uploaded for a project, newest first, so I can see what the assistant and triage are using and what failed.

## 3. Acceptance criteria
- **AC-1** Every upload attempt on `POST /api/modules/{moduleId}/brd` writes one `BrdUploads` row: success → `Indexed` with pages, OCR/skipped pages, chunks, embedding mode, warnings; rejection → `Failed` with the reason.
- **AC-2** `GET /api/projects/{projectId}/brd-uploads?moduleId=` returns the project's uploads newest first, each with module name and `isCurrent` (latest `Indexed` row of its module).
- **AC-3** Modules & BRDs shows an "Upload history" card for the selected project: document, module, pages (OCR), chunks, embeddings (Gemini / mock in a warning tone), status (Current / Replaced / Failed with reason), uploaded time; module filter; loading, empty and error states; refreshes after an upload.
- **AC-4** Documents indexed before this change appear once as Current (one-time, idempotent backfill from `ProjectModules`).
- **AC-5** Deleting a module removes its upload rows (cascade).

## 4. Ticket lifecycle impact
None.

## 5. API contract changes
`GET /api/projects/{projectId}/brd-uploads?moduleId=` → `BrdUpload[]` · 200 · 404 unknown project.

## 6. Data changes
New table `dbo.BrdUploads` (idempotent create + index); one-time `INSERT … SELECT` backfill for modules with a document and no rows (derived from existing data, not demo data). No secret columns.

## 7. UI
Modules & BRDs page only. Sushi tokens; light + dark; 1366px table, 375px stacked rows; no new primary button.

## 8. Emails & AI
None.

## 9. Security & safety
File names and counts only; file contents are not stored in the log.

## 10. Out of scope
Downloading or restoring old document versions (chunks of replaced documents are not kept).

## 12. Verification plan
`dotnet build -o <temp>`, `npm run build`; upload a valid and an invalid file to a temporary project on a test API instance, check rows and the endpoint, delete the project; open Modules & BRDs at 1366px and 375px in light and dark.
