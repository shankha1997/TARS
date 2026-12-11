# Spec: Report context & honest evidence

**Status:** Approved (owner GO, 2026-11-28) · **Owner:** TARS team · **Date:** 2026-11-28

## 1. Problem
SUP-1022 and SUP-1023 were reported from the HRMS **Territory Requisition** screen but arrived as **Dashboard** (`routePath /dashboard`, `pageUrl http://localhost:4200/dashboard`). The HRMS router stayed on `/dashboard` while the screen showed Territory Requisition, and `moduleNameProvider` was not wired, so the widget fell back to "Dashboard". TARS then triaged a vague "App not working" as a bug and "reproduced" it only because `GetUserDashboardItemList` returned `{"data":[]}`, which can be a perfectly normal empty dashboard. The lead was emailed about a bug that was not there.

## 2. Users & scenarios
- As a **reporter**, I want my report filed against the screen I was on, and to fix the module if it was guessed wrong.
- As a **developer/lead**, I want "bug reproduced" only when there is real evidence (an error, a failing call, or missing data the reporter actually complained about).
- As an **admin**, I want to notice when reports come from a host that is not the project's Base URL.

## 3. Acceptance criteria
- **AC-1** Given the HRMS passes `[routeProvider]`, when the report window opens, then `routePath` and the module match come from that provider, not from `router.url`.
- **AC-2** Given no `routeProvider` and `router.url` is `/dashboard` (or `/`), when the most recent captured call carries a non-empty `Menu_url` header, then that path is used as `routePath`.
- **AC-3** Given the window is open, when the reporter clicks "Not this page? Change", then they can pick one of the project's modules (from `GET /api/hrms/modules`), and the ticket is filed with that module name and its route pattern.
- **AC-4** Given a report that is not about missing data (e.g. "App not working"), when a captured API returns `200` with an empty list, then the run records a **note**, not a failure; with no other evidence the outcome is **No issue found**.
- **AC-5** Given a report about missing data ("data not loading", "no records", "empty", "not showing", "blank"…), when an API returns `200` with an empty list, then it still counts as reproduced.
- **AC-6** Given a vague report, the triage plan only checks that the reported page loads without an error popup or failing calls; it does not invent a feature-specific failure.
- **AC-7** Given the ticket's page URL host differs from the project's Base URL host, then the verification run carries a visible note saying so.

### Part 2 — dialog context (owner approved, 2026-11-28)
- **AC-8** Given the HRMS binds `[contextProvider]`, when a report is made while a dialog is open, then the ticket stores `pageContext` (screen title, breadcrumb, open dialogs: title, component, openedFrom) in `SupportTickets.PageContextJson`, and the ticket page shows "Reported inside: <dialog title>".
- **AC-9** Given a dialog in `pageContext`, triage is told which dialog the problem happened in, and its read-only plan opens that dialog first (e.g. click "+ Add New") before asserting.
- **AC-10** The Playwright runner never clicks a control whose selector names a write/destructive action (save, submit, delete, approve, reject, confirm, update, apply, send, upload); such steps are skipped with a note.
- **AC-11** `pageContext` is size-capped and never contains form values or tokens (titles/component names only); the widget shows "Reporting from: <dialog>" under Module.

## 4. Ticket lifecycle impact
None (same statuses; fewer false `AwaitingFix`).

## 5. API contract changes
- New: `GET /api/hrms/modules?projectCode=` (HRMS) → `[{ moduleName, routePattern }]` · 200 · 404 unknown project · 409 inactive. Names and routes only; no documents, chunk counts or ids.

## 6. Data changes
Part 2: `SupportTickets.PageContextJson NVARCHAR(MAX) NULL` (idempotent `ALTER` in `database/schema.sql`; not secret, readable by the MCP reader).

## 7. UI
HRMS kit report form: Module field keeps its auto-filled value; a small "Not this page? Change" link turns it into a select of the project's modules (loading and error states: link hidden if the list cannot be loaded). TARS UI: none.

## 8. Emails & AI
No new emails; no new AI touchpoint (triage prompt wording only).

## 9. Security & safety
`GET /api/hrms/modules` is read-only and returns only names and route patterns the HRMS already uses. `Menu_url` is read from the widget's own buffer; no token is involved.

## 10. Out of scope
Fixing the HRMS router itself (prompt add-on asks the HRMS agent to investigate).

## 11. Open questions / assumptions
- **Assumption:** `Menu_url` is Berger HRMS-specific; the widget reads it only when present (header name configurable via `pageHintHeader`, default `Menu_url`).

## 12. Verification plan
`dotnet build -o <temp>`, `npm run build`; mock-HRMS checks on a temporary project in `SupportAgentDb` (deleted afterwards): vague + healthy page with empty list → No issue found; "data not loading" + empty list → reproduced; error popup → reproduced; host mismatch note present. Kit compiled inside the Angular app. Re-run SUP-1023.
