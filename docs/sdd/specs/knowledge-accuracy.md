# Spec: Help assistant accuracy — every uploaded document counts

**Status:** Done 2026-11-29 (owner asked to "fix all of them with full confidence" after a test of the HRMS help chat) · **Owner:** product owner · **Date:** 2026-11-29

## 1. Problem
A 43-question test of the HRMS help chat (questions written from the Cluster Master and Territory Requisition BRDs and SOPs) found 17 wrong or missing answers:
- **Only one document per module counted.** Each module has a BRD *and* an SOP, but every upload replaced the module's chunks, so the Cluster Master BRD and the Territory Requisition SOP were invisible. Their facts ("Which emails are sent when a cluster is saved?", "What is the SOP number for Territory Requisition?") came back as out of scope or, worse, as an invented answer.
- **Keyword-only vectors.** The Territory Requisition BRD was indexed while Gemini embedding failed, so it had 256-d mock vectors. "Can I save it as a draft?" or "Can an approver send it back?" did not reach the passages that say "there is no draft" / "There is no Send Back".
- **PDF headings from table cells and wrapped sentences.** "Oracle" (a wrapped column header), "USER (+ CC)" (a wrapped cell) and the first line of the sentence "A requisition has four statuses: …" were taken as section headings. Their text disappeared from the chunk body and the real heading ("14 Status lifecycle") was lost.
- **Model inferred what the documents do not say.** It invented a reason for "don't forward approval emails", said new clusters "go through a requisition approval", and answered "out of scope" to "maximum length of a cluster name?" although the SOP says "up to 200 characters".
- **Follow-ups.** Any question under 8 words was searched together with the previous question, so a short new question ("Can I delete a cluster?") after a Territory question was searched as a Territory question.

## 2. Users & scenarios
- As an **admin**, I upload a module's BRD and its SOP (and a PRD if there is one); the help chat and triage use all of them. Uploading a file with the same name again replaces only that document.
- As an **admin**, I can remove one document from a module without deleting the module.
- As an **HRMS user**, I ask a question answered in any of those documents and get the documented answer with its source document; when the documents don't say something, I'm told so instead of getting a guess.

## 3. Acceptance criteria
- **AC-1** Uploading `B.pdf` to a module that already has `A.pdf` keeps `A.pdf`'s chunks and adds `B.pdf`'s. Uploading `A.pdf` again replaces only `A.pdf`'s chunks.
- **AC-2** `DELETE /api/modules/{moduleId}/documents?fileName=` removes that document's chunks (204; 400 without `fileName`; 404 when the module or document doesn't exist). Module totals update. File names match case-insensitively (SQL Server default collation), so `A.pdf` and `a.PDF` are the same document.
- **AC-3** `GET /api/projects/{projectId}/modules` returns per module `documents[]` (`fileName, chunkCount, pageCount, ocrPages, embeddingMode, uploadedAt`), and `chunkCount` / `brdPageCount` / `brdOcrPages` are totals over all documents; `brdFileName` is the latest document.
- **AC-4** Upload history: `isCurrent` is per document (latest indexed upload of that file whose chunks are in use); an older upload of the same file is **Replaced**, a removed document's uploads are **Removed**.
- **AC-5** Modules & BRDs lists each module's documents (name, chunks, pages, Gemini/mock) with a remove button (confirm dialog); the drop zone says "Add another document" (or "Drop a BRD, SOP or PRD here" when empty) with "a file with the same name replaces that document"; the chunk drawer shows each chunk's document and can filter by it. Loading/empty/error states, light + dark, 1366px and 375px.
- **AC-6** Existing data keeps working: chunks indexed before this change belong to the module's `BrdFileName` (idempotent backfill).
- **AC-7** PDF heading detection does not take as a heading: a line that continues into a lowercase line in the same paragraph, a line that does not start at the page's left text margin (and is not centred), or a wrapped table cell (a line right under a table row with no paragraph gap). Real numbered/bold headings at the margin are unchanged.
- **AC-7b** A PDF table row whose cells wrap onto several lines is stored as one row, merged column by column ("NO MANPOWER | Exactly 1 | Not required | Hidden, saved as none | …"; "… | Oracle user | Recruitment"). Lines are merged only when nothing is ambiguous (no paragraph gap, no full-width text line, no cell spanning two columns, not two complete rows); a heading right above a table stays a heading.
- **AC-7c** Indexing a document waits for Gemini's `retryDelay` when the per-minute embedding quota is used up (≤ 60 s per wait, 4 tries per batch, ≤ 150 s of waiting per document) instead of falling back to mock vectors at once; a used-up daily quota still falls back.
- **AC-7d** A PDF sub-heading keeps its parent: after a top-level numbered heading ("06 Procedure 2 — Raise a new territory requisition"), headings without a top-level number are stored as "parent › child" ("06 Procedure 2 — … › C. Territory details section"; "3 Leave rules › 3.2 Leave balance"). Headings before the first numbered one (cover title, "Contents") keep their own title. A numbered heading stays a heading even when a lowercase bullet follows it.
- **AC-7e** Two uploads to the same module at once are serialised (the module row is locked for the transaction); a file name over 255 characters is rejected with 400; legacy chunks without a document name are named "Earlier upload" so they can be removed.
- **AC-8** Help-assistant excerpts and sources carry the document name (`sources[].documentName`, additive), so "From:" can say which document. Passage fallback stitches chunks of one document only.
- **AC-9** The answer prompt: a statement that something does not exist or is not possible *is* the answer; if the question assumes something the excerpts contradict, say so; never state reasons, rules or consequences the excerpts don't state; answer the documented part of a partly covered question and say what isn't documented; keep required steps (merge, don't drop).
- **AC-10** Follow-up retrieval: the question is embedded alone **and** together with the previous user question (one batch call); each chunk takes the better of the two scores (combined score slightly discounted), so a real follow-up still finds its topic and a new short question is not pulled to the old topic. A question that names a module (a word of any module name, e.g. "cluster", "territory") is searched on its own only.
- **AC-11** Top-K excerpts 6 → 8 (several documents per module now); answers may have up to 10 steps (was 8) and must run the documented procedure to its end (final save/confirm).
- **AC-17** When Gemini cannot embed the question (daily quota used up, outage), the chunks of that space are searched by keywords (lexical vectors built from chunk text on the fly, mock gate) instead of being skipped; the answer model still writes the reply. Triage retrieval does the same. Before this, an exhausted embedding quota made every question "outside my knowledge".
- **AC-16** When at least two excerpts belong to the best excerpt's section family (same top-level numbered section, same document) and that family is small (≤ 10 chunks), its missing chunks are added to the excerpts (≤ 6), so a procedure split into sub-sections ("A. Open the form" … "D. Save") is answered completely.
- **AC-15** Ranking (not the out-of-knowledge gate) adds up to `Knowledge:TitleMatchWeight` 0.08 when the question's words appear in a chunk's section title, weighted by how rare each word is among the project's section titles ("statuses" → "14 Status lifecycle" counts, "territory" counts little).
- **AC-12** Re-running the 43-question set: every question answered in the documents is answered correctly; out-of-scope and injection questions still get the out-of-knowledge reply.

## 4. Ticket lifecycle impact
None. Triage retrieval (`RagDocumentService.RetrieveAsync`) now searches all of a module's documents and scores each vector space separately (as the help assistant does).

## 5. API contract changes (`docs/sdd/API.md`)
- `GET /api/projects/{projectId}/modules` — adds `documents[]`.
- `DELETE /api/modules/{moduleId}/documents?fileName=` — new: 204 · 400 · 404.
- `POST /api/modules/{moduleId}/brd` — adds or replaces one document (by file name) instead of replacing the module's chunks; 400 for a file name over 255 characters.
- `GET /api/projects/{projectId}/brd-uploads` — adds `isReplaced`; `isCurrent` per document.
- `GET /api/modules/{moduleId}/chunks` — adds `documentName`.
- `POST /api/hrms/knowledge/ask` — `sources[]` adds `documentName` (the file name, e.g. "Cluster Master - SOP.pdf"; additive; existing widgets ignore it).

## 6. Data changes (`database/schema.sql`, idempotent)
`ModuleDocChunks.DocumentName NVARCHAR(255) NULL` + index `(ModuleId, DocumentName)`; one-time backfill `DocumentName = ProjectModules.BrdFileName` where NULL (derived from existing data, not demo data). No secret columns. Document metadata (pages, OCR, embedding mode, time) comes from the latest `Indexed` `BrdUploads` row of that module + file name.

## 7. UI
Modules & BRDs only (document list per module, remove button `btn-ghost` icon with `aria-label`, drop-zone text, chunk drawer document label + filter, Upload history Removed state). No new primary button. HRMS kit widget shows the document in "From:" when present.

## 8. Emails & AI
No emails. No new AI touchpoint: query embedding (touchpoint 2) now embeds two texts in one batch for follow-ups; the answer prompt (touchpoint 6) gets stricter rules.

## 9. Security & safety
Remove-document is an admin endpoint like upload/delete module. File names are matched exactly as stored (parameterised SQL). BRD/question text stays data; the stricter prompt keeps the injection rules.

## 10. Out of scope
Changing the HRMS app's own copy of the widget (`D:\BERGER.HRMS…`): it keeps showing "module · section, p. N" until it adopts `documentName`. Re-embedding mock chunks automatically (re-upload instead).

## 11. Open questions / assumptions
- **Assumption:** a document is identified by its file name within a module (re-upload with the same name = new version). Different names = different documents.

## 12. Verification plan
`sqlcmd … schema.sql`; `dotnet build`; `npm run build`; re-upload the four PDFs (BRD + SOP per module) through the API and check `documents[]`, chunk counts, Gemini embeddings and section titles via `tars-sql`; re-run the 43-question script and read every answer; ask questions in the HRMS help chat in the browser (including a follow-up); open Modules & BRDs at 1366px/375px in light and dark.
