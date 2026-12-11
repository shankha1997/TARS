# Spec: Help assistant — intents, action requests and original-document delivery

**Status:** Done 2026-11-30 (owner answered §11: SQL storage, edit the HRMS widget, add xUnit, no HRMS write actions) · **Owner:** product owner · **Date:** 2026-11-30

## 1. Problem
Seen in the HRMS help chat (screenshots 2026-11-30):
- "Can you create a cluster?" got a how-to guide. The user asked TARS to *do* it; TARS can't, and should say so first.
- "Give me the SOP of cluster" got a summary with citations. The SOP PDF was uploaded, but TARS only keeps its text chunks: **the original file is not stored anywhere today**, so it cannot be sent.
- "I could not reach the support service" is the widget's message for a network failure (HTTP status 0). The API was down while it was being restarted; there is no retry and nothing tells a missing document from a service outage.

## 2. Users & scenarios
- "Can you create a cluster?" → "I can't create clusters in the HRMS myself. You can do it in Master › Organization Master › Cluster Master. Want the steps?"
- "Give me the SOP of Cluster Master" → "Here is the official Cluster Master SOP." + the original uploaded PDF to open/download.
- "How do I create a cluster?" / "What is a cluster?" → today's grounded answer with citations (unchanged).
- "Give me the transfer SOP" with no such document → "I couldn't find that document among the uploaded ones…" + offer guidance. Two equally good matches → ask which one.

## 3. Acceptance criteria
- **AC-1 Intents.** Each question is classified with the conversation as one of `how_to`, `information`, `execute_action`, `document_request`, `action_status`, `clarify`. Classification is part of the existing answer call (touchpoint 6, same JSON) — no seventh AI touchpoint. The examples table of the request (13 cases) is the test set.
- **AC-2 Actions.** TARS has **no** HRMS write capability (golden rule 6: never perform write actions against the live HRMS). `execute_action` and `action_status` return `reason: "actionUnsupported"`: a clear "I can't do this in the HRMS myself" + the documented navigation path when the documents have it + an offer of step-by-step guidance. Never a how-to guide as the first reply, never a claim that something was done. A capability registry is kept (empty) so a future supported action can be added behind its own spec.
- **AC-3 Original files kept.** Every successful upload stores the original bytes (exact copy, SHA-256 recorded) per module + file name; re-upload replaces, remove-document and delete-module delete it. Documents uploaded before this change have no file until re-uploaded (their chunks keep working).
- **AC-4 Document delivery.** `document_request` matches the request against the project's documents (file name, module name, document type words such as SOP/BRD/PRD/manual, plus the model's pick from the list of available documents). One clear match → `reason: "document"`, a short line and `attachments[]` `{ documentName, moduleName, sizeBytes, downloadUrl }`; no summary, no regenerated file. The PDF is the uploaded bytes, unchanged.
- **AC-5 Ambiguous / missing.** Several equally good matches → `reason: "clarify"` with the candidates; none → `reason: "documentNotFound"` + offer guidance. A document that is indexed but has no stored file → `documentNotFound`-style message saying it must be re-uploaded (never a summary instead).
- **AC-6 Download link.** `downloadUrl` is a short-lived signed link (HMAC with `App:HmacSecret`, 15 min, bound to project + module + file) served by `GET /api/hrms/documents/{token}` as `application/pdf` (or the original type) with `Content-Disposition`. Bad/expired token → 404/410; never a storage path; only that project's documents.
- **AC-7 Errors.** File read failure → `reason: "documentUnavailable"` ("couldn't fetch the document right now, try again"), never "not found". The widget (kit + HRMS copy) shows a **Try again** button that resends the same question on network/timeout errors; one automatic retry for status 0, no loops.
- **AC-8 Regression.** How-to and information answers, citations, follow-ups, gate, typo handling and keyword fallback unchanged; the 48-question set still passes.
- **AC-9 Widget.** Attachment card (file icon, name, size, Download/Open) in the kit and in the HRMS app's copy; clarify candidates as buttons that send "Give me <document>".

## 4. Ticket lifecycle impact
None.

## 5. API contract changes
- `POST /api/hrms/knowledge/ask`: response adds `intent`, `attachments[]`, `candidates[]`; `reason` adds `document | documentNotFound | documentUnavailable | actionUnsupported | clarify`.
- New `GET /api/hrms/documents/{token}` → file · 404 · 410 expired.
- `POST /api/modules/{id}/brd` stores the original; `GET …/modules` `documents[].hasFile`.

## 6. Data changes
New `dbo.ModuleDocumentFiles` (ModuleId FK cascade, FileName, ContentType, SizeBytes, Sha256, Content VARBINARY(MAX), UploadedAt; unique ModuleId+FileName) — *or* files on disk, see §11 Q1. `KnowledgeQueries` logs `Intent`.

## 7. UI
TARS Modules & BRDs: "original stored / re-upload to enable download" per document. Kit + HRMS widget per AC-7/AC-9. Sushi tokens, light/dark, 375/1366.

## 8. Emails & AI
No emails. No new touchpoint: intent + document pick are added fields of touchpoint 6's JSON.

## 9. Security & safety
Public endpoint like today's ask; files only through signed, expiring, project-scoped links; no paths exposed; the requested document name is matched only against the project's own documents. Prompt-injection rules unchanged.

## 10. Out of scope
Performing HRMS write actions (would need its own spec and owner approval against golden rule 6). Generating new PDFs.

## 11. Open questions (owner)
- **Q1** Store originals in SQL (`VARBINARY`, recommended: backed up with the DB, cascade deletes) or on disk under the API?
- **Q2** May I change the HRMS app's own widget (`D:\BERGER.HRMS\Berger.HRMS.fe.Angular\src\app\support\…`), outside this repo? Without it the real HRMS chat cannot show the attachment.
- **Q3** Automated tests need a test project (xUnit = new NuGet dependency). Add it, or keep scratch harnesses + the question set?
- **Q4** Confirm: no HRMS write actions; "Can you create a cluster?" gets the limitation + guidance offer.

## 12. Verification plan
Builds; question set + intent table via the API; download link (valid, expired, other project) via curl; HRMS chat in the browser (SOP request → PDF opens; "Can you create a cluster?"; API stopped → Try again); Modules & BRDs 375/1366 light/dark.
