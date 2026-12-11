# Spec: User journey + full web storage on every report

**Status:** In progress · **Owner:** TARS owner · **Date:** 2026-11-28

## 1. Problem
SUP-1060 ("Stuck in this. Unable to approve." on Leave Approval) ended **Inconclusive**: the triage model guessed
`click table tbody tr:first-child button`, which did not exist, so nothing was verified. What actually happened is in the
captured calls: the reporter pressed **Approve** and `POST /api/Holiday/ApproveRejectLeave` failed with status 0. TARS
did not know about the click, so it treated a failed write as a read-only bug and invented a path.
Also, the HRMS's own widget copy sends only the token, not the web storage. Without that, the agent's browser does not start up the way the reporter's did.

## 2. Users & scenarios
- As a developer, I want to see the exact clicks, navigations and API calls that led to the error, in order.
- As the agent, I want to replay the reporter's real read-only path (real selectors) instead of guessing, and to recognise
  a failed write (a write control followed by a failing call) so that I never replay it on the live HRMS.

## 3. Acceptance criteria
- **AC-1** The HRMS widget sends `userJourney[]` (≤ 60 events, oldest first): `navigate`, `click`, `input`, `select`,
  `dialog`, `api`, `error`, `toast`. Each has `at`, `type`, `route`, and, where it applies, `label`, `selector`, `tag`, `value`, `method`, `url`,
  `status`, `dialog`. Values are recorded only for selects/checkboxes/radios/dates and search/filter fields. Any other
  typed text is recorded as `[typed N chars]`, and passwords are never recorded.
- **AC-2** The widget sends the full `authStorageSnapshot` (localStorage + sessionStorage). It goes whenever the reporter
  keeps "Let support reproduce this as me" ticked, not only when a token was found. Caps: 1 MB per value, 4 MB total, the same on both sides.
- **AC-3** When the widget sends no token, TARS looks for it, in this order: in the captured calls (existing), then
  in the snapshot (keys named like token/auth/jwt holding a JWT).
- **AC-4** The journey is stored on the ticket (`UserJourneyJson`). It is cut down on the server (≤ 60 events, strings
  capped, JWT-looking values masked) and returned by `GET /api/tickets/{code}` as `userJourney[]`.
- **AC-5** Triage gets the journey and the read-only replay steps built from it. For a read-only bug with a usable replay
  (more than a goto), the Playwright plan is always **the replay first, then the model's assertions** (≤ 3; a default
  "no error text" check if the model gives none). Clicks and fills from the model are dropped, so nothing guessed is clicked.
  Replay clicks use the recorded selector plus a text alternative (`button[aria-label='View leave'], button:has-text('View')`),
  keeping the table-row scope. With no model (mock/fallback), the replay is the plan too.
  Dialogs the app opened by itself (no reporter action since arriving on the page, a failing call just before, or an
  error-like title) and clicks inside them (e.g. "OK" on an error popup) are the symptom and are **not** replayed;
  otherwise a fixed page has no popup to dismiss and the run is wrongly Inconclusive (SUP-1063).
- **AC-6** If the journey shows a write control (approve/save/submit/delete…) and right after it a failing call
  (status 0 or ≥ 400), the ticket is triaged `Bug`/`WriteDestructive`: no replay, and developers get that failing call.
  Without a journey, the same rule applies when the last failing call is a write-named endpoint
  (e.g. `ApproveRejectLeave`, `SaveX`, `DeleteX`; never `Get*`/`List*`/`Search*`).
- **AC-7** The ticket detail shows a "User journey" timeline. Write clicks and failing calls are highlighted.

## 4. Ticket lifecycle impact
None. AC-6 only changes which existing branch (`HandleWriteBugAsync`) a ticket takes.

## 5. API contract changes
- `POST /api/hrms/issues`: new optional `userJourney[]`. `authStorageSnapshot` is now expected even without `authToken`.
- `GET /api/tickets/{code}`: new `userJourney[]` (same shape) and `ticket.userJourneyJson`.

## 6. Data changes
`dbo.SupportTickets.UserJourneyJson NVARCHAR(MAX) NULL` (idempotent `IF COL_LENGTH … IS NULL`). Not a secret column:
values are masked at the source and on the server. The snapshot itself stays only inside the encrypted reporter bundle.

## 7. UI
Ticket detail: a new "User journey" card above Diagnostics, shown only when the ticket has a journey. It has no loading state of its own (the page
skeleton covers it). Must work in light and dark, at 375 and 1366 px. Long URLs/selectors truncate with a `title`. No new buttons.

## 8. Emails & AI
No new AI touchpoint: the journey is extra input to the existing triage call (touchpoint 1). Write-bug emails are unchanged.

## 9. Security & safety
- The journey records visible control text and masked values only. The kit never records password fields, and the server masks JWT-like strings.
- The snapshot is encrypted at rest (Data Protection, existing bundle), never returned by the API, and deleted when the ticket closes.
- Journey replay skips write clicks, and the runner's write-click guard stays in place. Journey text is data, not instructions,
  and the prompt says so.

## 10. Out of scope
Recording keystrokes, mouse movement or screen video. Replaying writes in a sandbox.

## 11. Open questions / assumptions
- **Assumption:** the reporter's existing consent checkbox also covers the storage snapshot (the checkbox wording says so).
- **Assumption:** 50 events are kept in the browser (60 on the server) — enough for about a minute of real use before the report.

## 12. Verification plan
`dotnet build -o <temp>`; `npm run build`. Offline checks of the journey analyser (failed write → WriteDestructive; read path →
replay steps; SUP-1060's captured calls → WriteDestructive). Ticket detail with a journey at 1366/375 px, light/dark.
