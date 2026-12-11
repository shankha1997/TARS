# Spec: Developer outcome "Not a code bug"

**Status:** Done 2026-11-30 (owner chose this outcome) · **Owner:** product owner · **Date:** 2026-11-30

## 1. Problem
On SUP-1069 the developer's finding was "User don't have access to the territory requisition page so the user can't raise." The developer verification page only offers **Confirmed fixed** + note, which asks the reporter to try again — wrong for a diagnosis that is not a code fix (access, setup, master data, usage).

## 2. Acceptance criteria
- **AC-1** The verification page offers two outcomes: **Fixed — ask the reporter to confirm** (today's flow, unchanged) and **Not a code bug — close the ticket** (access, setup, data or usage). Both need the developer email and a 5–300 char note.
- **AC-2** `POST /api/tickets/{code}/dev-confirm` accepts `outcome: "fixed" | "notBug"`. Without `outcome`, `isFixed: true` means "fixed" (existing callers). `notBug` is allowed while the ticket waits for a developer (AwaitingFix, NeedsMoreInfo, Escalated) on the write and the read track.
- **AC-3** `notBug` closes the ticket as `ExpectedBehaviorClosed`, stores the note (`DevFixNote`), adds a `DevNotBug` run ("Developer X closed it as not a code bug: …"), sets the reporter explanation from the note, and emails the reporter when the report has an email. No retest, no confirmation request.
- **AC-4** The ticket page shows the run as "Developer: not a code bug".

## 3. Lifecycle
New transition AwaitingFix / NeedsMoreInfo / Escalated → ExpectedBehaviorClosed by developer decision (no new status).

## 4. API
`DevConfirmDto` adds `outcome?`; response unchanged (`{ ticketCode, status, reporterEmailed }`).

## 5. Data / AI / security
No schema change, no AI. Note is HTML-escaped in the email.

## 6. Verification
Build both apps; apply the owner's remark to SUP-1069 through the page; check status, run and ticket page.
