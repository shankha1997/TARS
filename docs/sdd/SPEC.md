# SPEC.md — TARS product specification

**Status:** living document · **Owner:** product owner · **Last updated:** 2026-11-28

## 1. Problem
HRMS users report problems in free text that support teams triage by hand: many are expected behaviour per the BRD, some are change requests, and real bugs reach developers without a reproduction. Fixes are rarely confirmed with the reporter.

## 2. Users
| User | Needs |
|---|---|
| HRMS end user (reporter) | Report from the page they are on; get a clear answer; confirm the fix in two clicks |
| Developer / QA | A reproduced bug with the failing request (cURL), screenshot and the BRD rule; a way to confirm the fix |
| Team lead | Change requests and escalations routed to them |
| Support admin | Configure projects, teams, modules and BRDs; watch tickets live |

## 3. Capabilities
1. **Report intake** — `POST /api/hrms/issues` from the HRMS widget with page URL, route, description, optional screenshot, console errors, recent API calls and reporter session (encrypted at rest). Returns `202` with a tracking URL.
2. **Module matching** — route patterns per module (`/hr/leave-apply`, `/hr/employee/*/profile`), fallback by module name.
3. **BRD/PRD RAG** — upload `.pdf .docx .md .txt` per module. PDFs keep lines, paragraphs, headings and table rows; scanned or garbled pages are OCR'd with Gemini; DOCX headings and rule tables are kept; chunks stay inside a section and carry page numbers; top-5 chunks (with section and page) go to triage. Spec: `specs/brd-reader.md`.
4. **Triage** — multimodal Gemini call → Expected behaviour / Change request / Bug, plus ReadOnly / WriteDestructive for bugs, violated BRD rule and a reporter explanation.
5. **Reproduction** — read-only bugs only: Playwright logs in (project test login or reporter session), reruns steps, flags failing/empty API calls, captures cURL + screenshot. Retest after "Fixed".
6. **Routing & email** — reporter explanations, developer bug mails, lead change-request/escalation mails, HMAC-signed 2-click reporter confirmation, IMAP reply classification (Fixed / NeedInfo / WontFix).
7. **Developer verification page** — `/dev-verify/{code}` for write/destructive bugs.
8. **Admin UI** — Project Master, Teams & Leads, Modules & BRDs, Support Tickets (live), HRMS API & Kit.
9. **Help assistant (HRMS support window)** — opens first when users click Help: step-by-step guidance from the project's BRD/PRDs with sources, follow-ups, out-of-knowledge reply; "Report a bug" opens the bug reporter. Spec: `specs/process-guide.md`.

## 4. Ticket lifecycle
Defined in [../FLOW_AND_UX_PLAN.md](../FLOW_AND_UX_PLAN.md) §4. Any change to states or transitions needs a spec.

## 5. Rules
- Write/destructive bugs are **never** replayed on a live system.
- Reporter tokens are used only for read-only reproduction and purged when the ticket closes or expires.
- Every email that asks for action carries a signed, single-purpose link.
- Exactly six AI touchpoints (embedding of chunks, embedding of queries, triage, reply classification, OCR of scanned/garbled BRD pages, help-assistant answers).
- The help assistant answers only from the requesting project's BRD/PRDs; anything else gets the out-of-knowledge message.

## 6. Quality bar
- Every screen: loading, empty and error states; works at 375px and 1366px+; light and dark theme; Sushi tokens only.
- One scroll container per view; no horizontal page scroll; tables truncate long values.
- API errors are human-readable; the UI never shows a raw stack trace.
- No secrets in the repository.

## 7. Non-goals (for now)
- Authentication for the admin UI (local/intranet tool today) — see PLAN.md phase 3.
- Multi-tenant hosting, payments, mobile apps.

## 8. Glossary
**BRD/PRD** business/product requirements document · **Module** functional area of the HRMS with a route pattern · **Chunk** an embedded section of a BRD · **Track** the path a ticket takes after triage.
