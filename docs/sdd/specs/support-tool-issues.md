# Spec: Reports about the support window itself

**Status:** Approved (owner "GO", 2026-11-28) · **Owner:** TARS owner · **Date:** 2026-11-28

## 1. Problem
SUP-1043: the reporter's first "Report a bug" attempt stayed on "Submitting…" (and a help-assistant answer on "Writing an answer…")
while the TARS API was restarting. They reported it again as "App not working" with a screenshot of the stuck support window.
TARS treated it as a Territory Requisition problem: it ran a page health check, the page loaded, and the ticket was closed as
*No issue found*. Three causes:
1. The API ran in mock Gemini mode (empty key), so the screenshot was never read.
2. The live triage prompt never asks the model to read the screenshot, and the "vague report → page health check" rule wins.
3. TARS has no idea that a report can be about its own support window, and does not use what it knows about itself (it had
   just restarted).

## 2. Users & scenarios
- As a reporter, when the support window itself hangs, I want TARS to understand that and tell me what happened, not to test an HRMS page I never complained about.
- As an TARS admin, I want such tickets marked as a support-tool problem, with the evidence, without HRMS developers being emailed.

## 3. Acceptance criteria
- **AC-1** *(revised 2026-11-28, SUP-1055)* Given live Gemini and a screenshot showing the support window (e.g. "Report a bug" with "Submitting…", "How can I help?" with "Writing an answer…"), when the ticket is triaged, then `triageType` is `SupportTool`, a "Support window check" run is recorded, and a **read-only page check** of the reported route runs (goto + `assertNotVisible` of error text; failing/empty API calls detected automatically; never a save/submit). Then:
  - **AC-1a** page check passes → status `SupportToolIssue`, no developer email; the explanation says the page was checked and works.
  - **AC-1b** page check fails → `triageType` becomes `Bug` (`ReadOnly`), status `AwaitingFix`, developers get the normal "Bug reproduced" email with the evidence and a note that the report came through a stuck support window; the reporter is told.
  - **AC-1c** page check is inconclusive (HRMS unreachable, no session) → status `SupportToolIssue`, no developer email; the run says the page could not be checked so an admin can Re-run verification.
  - **AC-1d** Re-run: emails go out only when the outcome changes (SupportToolIssue → AwaitingFix emails developers; AwaitingFix → passes sends the existing "no action needed" email).
- **AC-2** The triage prompt tells the model to read an attached screenshot first and to prefer what it shows over a vague description. A screenshot of an HRMS screen (not the support window) still follows the normal Bug / Expected / Change rules.
- **AC-3** Given the TARS API started less than 10 minutes before the report was created, the triage prompt and the ticket's "Support window check" run state "The support service restarted at HH:mm UTC, N min before this report."
- **AC-4** Offline triage (mock mode or every model failing): a description that names the support window (help assistant / support window / report button / "Submitting…" / "Writing an answer…" / "could not reach support" / TARS) is `SupportTool`. "Submit stuck" alone is **not** (HRMS forms have Submit buttons too) unless the support service restarted within 10 minutes before the report.
- **AC-5** Offline triage with a screenshot it cannot read and a vague description ("app not working"): if the page health check passes, the ticket is **not** closed as No issue found; it goes to `NeedsMoreInfo` with the note that a person must look at the screenshot.
- **AC-6** A `SupportToolIssue` ticket shows a "Support tool issue" status, a "Support tool" triage badge, a "Support window check" run explaining why the HRMS was not replayed, and an Actions note that no HRMS developer was notified. It counts as resolved (terminal).
- **AC-7** The reporter is told (ticket explanation; email when mail is on) that the problem was with the support window, and asked to try again.
- **AC-8** Kit: "Submit" can never stay on "Submitting…": after 60 s without an answer it stops and says the report was not sent and to try again.

## 4. Ticket lifecycle impact
New triage type `SupportTool`; new terminal status `SupportToolIssue`:
`Analyzing ─► SupportToolIssue (reporter told to retry; no developer email)`.
Read-only track: `Reproducing ─► NeedsMoreInfo` also when an offline triage could not read the screenshot of a vague report (AC-5).
Stepper: Received → Analyzed → Support tool issue · closed. `docs/FLOW_AND_UX_PLAN.md` §4 updated.

## 5. API contract changes
No new endpoint. `TicketDetail.ticket.triageType` may be `SupportTool`; `status` may be `SupportToolIssue`; `runs[].runType` may be `SupportCheck` (noted in `docs/sdd/API.md`).

## 6. Data changes
None (existing string columns).

## 7. UI
Ticket list and detail: status label "Support tool issue" (warning), triage badge "Support tool", run label "Support window check" with a neutral "Not replayed" pill, Actions note, stepper track. Light + dark, 375 + 1366.

## 8. Emails & AI
Reporter email (when mail is enabled) for `SupportToolIssue` and for the AC-5 review case. No developer email. No new AI touchpoint: the screenshot was already sent with touchpoint 3 (multimodal triage); only the prompt changes.

## 9. Security & safety
Screenshot text and ticket text stay data: the prompt rule only adds a classification. No HRMS replay happens for support-tool tickets (less live traffic, not more). The restart time is the API process start time; nothing secret.

## 10. Out of scope
Logging failed help-assistant requests (a request that never reaches the API cannot be logged by it); editing the HRMS repo (the HRMS copy of the widget gets a prompt section instead).

## 11. Open questions / assumptions
- **Assumption:** `SupportToolIssue` is terminal: the HRMS team has nothing to do, and the reporter is asked to retry. Admins see it in the list by its warning pill.
- **Changed 2026-11-28 (owner, after SUP-1055):** a support-window report may hide a real HRMS fault, so the reported page is always checked read-only (AC-1a–d). One extra read-only Playwright run per support-window ticket is accepted.
- **Assumption:** 10 minutes is the "just restarted" window.

## 12. Verification plan
`dotnet build` + `npm run build`; E2E against the mock HRMS with a support-window screenshot + "App not working" (live and mock), an HRMS-page screenshot staying a normal bug, mock keyword cases, the AC-5 review case; re-run SUP-1043 on a test instance; ticket detail in the browser at 1366/375, light/dark; kit compiled under the strict ngc check.
