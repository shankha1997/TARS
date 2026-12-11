# Spec: Write-bug confirmation in strict order (Awaiting fix → Dev confirmed → Reporter confirmed)

**Status:** Done (approved 2026-11-28, "GO") · **Owner:** TARS owner · **Date:** 2026-11-28

## 1. Problem
SUP-1064 (write bug, `SaveStoreCluster` → 404) got stuck at **Awaiting reporter** (`PendingUserConfirm`). The developer
confirmed the fix, and TARS asked the reporter to confirm by email. But the report had **no reporter email** (the
HRMS sends `reporterRole`, not `reporterEmail`), so the email went nowhere (it was only logged to `logs/emails/`). In
this state TARS has no way forward: Re-run is refused, the dev page refuses a second confirmation, and the ticket page
has no button. The only way out was the signed links in a log file.

The owner's rule: the write track runs **one step after another, never skipped**:
1. **Awaiting fix**
2. **Dev confirmed** (only if a fix was made)
3. **Reporter confirmed** (the reporter says it works, or that it is still broken)

## 2. Users & scenarios
- As a **support person**, when the reporter can't be emailed (or answers by phone/chat), I record their answer on the
  ticket page so the ticket can move on, without skipping the reporter step.
- As a **developer**, I can confirm a fix only when the ticket is actually waiting for one.
- As a **lead**, I can see on the ticket who confirmed each step, when, and how.

## 3. Acceptance criteria
- **AC-1 (order)** A write/destructive ticket moves only `AwaitingFix → PendingUserConfirm → Closed | Escalated`.
  `Closed` is reached **only** by a reporter answer, never automatically (not even when there is no reporter email).
- **AC-2 (dev step guard)** `POST /dev-confirm` is accepted only for `actionType = WriteDestructive` tickets in
  `AwaitingFix`, `NeedsMoreInfo` or `Escalated` (a new fix after "still broken"). Any other state → 409 with a message
  naming the current status (today it also accepts e.g. `Analyzing` or `Error`). A developer's "Fixed" email reply on
  a write ticket follows the same rule: it is ignored (logged) in any other state, and when accepted it adds a `DevConfirm` run.
- **AC-3 (reporter step guard)** A reporter answer (email link or the new recorded answer) is accepted only in
  `PendingUserConfirm`, so it can't come before the developer step and can't be given twice. Otherwise → 409 (the email
  link keeps its "Already recorded" page).
- **AC-4 (record the reporter's answer)** New `POST /api/tickets/{code}/reporter-confirm` with
  `outcome` (`fixed` | `broken`), `recordedBy` (3–200 chars) and `note` (5–300 chars, how the reporter answered).
  `fixed` → `Closed`; `broken` → `Escalated`, and the Team Lead gets the same escalation email as for the link, with
  "recorded by … : note" added.
- **AC-5 (no reporter email)** When the developer confirms and the ticket has no reporter email, no email is sent to
  nobody. The ticket still goes to `PendingUserConfirm`, and the ticket page shows a warning: "No reporter email: the
  confirmation request could not be sent. Ask the reporter and record their answer below."
- **AC-6 (audit trail)** Each confirmation adds a row to the ticket's Verification runs, so the steps read in order:
  - `DevConfirm`: "Developer X confirmed a fix: note"
  - `ReporterConfirm`: "Reporter answered 'Yes, it works' via the email link", or "Recorded by Y on behalf of the
    reporter: Still broken. Note: …"

  Shown as "Developer confirmed" / "Reporter confirmed", with pills "Confirmed" / "Still broken".
- **AC-7 (UI per step)** Actions card on a write ticket:
  - `AwaitingFix` / `NeedsMoreInfo` / `Escalated`: as today (Open Dev Verification Page primary + copy link).
  - `PendingUserConfirm`: "Developer confirmed — waiting for the reporter", the AC-5 warning when there is no email,
    and a "Record reporter's answer" form: Recorded by, Note, **Reporter says it works** (primary) and **Still broken**
    (secondary). Each button asks for confirmation in a modal first. No dev-verify primary button in this state.
- **AC-8 (dev page copy)** After the developer confirms on `/dev-verify/:code`, the success message says the reporter
  was emailed, or, with no reporter email, that support will record the reporter's answer on the ticket page.
- **AC-9** The stepper keeps its labels and order (Received → Analyzed → Awaiting fix → Dev confirmed → Reporter confirmed → Resolved).

## 4. Ticket lifecycle impact
No new statuses. Transitions tightened (AC-1–3). `docs/FLOW_AND_UX_PLAN.md` §4: write track line gets
"(email link or answer recorded by support)" and the dev-confirm guard.

## 5. API contract changes (`docs/sdd/API.md`)
- **New** `POST /api/tickets/{ticketCode}/reporter-confirm`, from the UI (ticket page). Request: `outcome` (`fixed`|`broken`),
  `recordedBy` (3–200), `note` (5–300). Response: `{ ticketCode, status }`. Codes: 200 · 400 validation · 404 ·
  409 not `PendingUserConfirm`.
- **Changed** `POST /api/tickets/{ticketCode}/dev-confirm`: 409 also when the ticket isn't write/destructive or isn't in
  `AwaitingFix` / `NeedsMoreInfo` / `Escalated`. "Reporter emailed" becomes "reporter emailed when an email is known".
- `GET /api/tickets/{ticketCode}`: `runs[].runType` may be `DevConfirm` or `ReporterConfirm`.

## 6. Data changes
None. The trail uses `VerificationRuns` (`RunType` is `nvarchar(60)` with no check constraint).

## 7. UI
- `ticket-detail.component.ts`: AC-7 states, confirm modal (`ConfirmService`), toasts on success/error, run labels.
- `dev-verify-page.component.ts`: AC-8 copy.
- `core/api.service.ts` + `core/models.ts`: `reporterConfirm()` + `ReporterConfirm` model.
- Light + dark, 1366 and 375 px. Only one primary button per state.

## 8. Emails & AI
- Recorded `broken`: Team Lead escalation email (existing template, plus who recorded it and the note).
- Recorded `fixed`: no email (as for the link today).
- Dev confirm with no reporter email: no email.
- No new AI touchpoint.

## 9. Security & safety
- The new endpoint has the same trust level as the other ticket actions (`rerun`, `simulate-dev-reply`): TARS's UI
  has no sign-in today. `recordedBy` is free text and stored, not verified.
- Inputs are length-checked and HTML-encoded in emails. Nothing is replayed on the HRMS.

## 10. Out of scope
- Asking the reporter inside the HRMS support window ("Your report SUP-1064 has a fix — does it work now?"). This
  needs a kit + HRMS change and a way to know which tickets belong to an anonymous reporter. Possible follow-up.
- Sending `reporterEmail` from the HRMS. This is an HRMS integration fix (`[reporterEmail]="currentUser.email"`,
  `hrms-integration-kit/INTEGRATION.md`), tracked as a task, not code here.

## 11. Open questions / assumptions
- **Assumption:** support may also record an answer when the reporter does have an email (they answered by phone).
  The form is shown in `PendingUserConfirm` either way, and the warning only when the email is missing.
- **Assumption:** `Escalated` → a new developer confirmation → `PendingUserConfirm` again (the loop repeats in order).

## 12. Verification plan
- `dotnet build -o <temp>`, `npm run build`.
- API (restarted on :5055), on a throwaway write ticket sent through `POST /api/hrms/issues` with no reporter email:
  - dev-confirm in `Analyzing`/`Error` → 409;
  - dev-confirm in `AwaitingFix` → `PendingUserConfirm` with no email logged;
  - reporter-confirm before dev-confirm → 409; `fixed` → `Closed` + a `ReporterConfirm` run; a second answer → 409;
  - `broken` on another ticket → `Escalated` + the lead email (logged or sent).
- SUP-1064 itself: record the reporter's real answer only when the owner gives it (it closes or escalates a real ticket).
- Browser: ticket page in each write state at 1366/375 px, light/dark; dev-verify success copy.
