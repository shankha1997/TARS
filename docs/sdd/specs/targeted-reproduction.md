# Spec: Reproduce on the screen the report is about, with a screenshot per step

**Status:** Done 2026-11-30 (owner GO) — AC-6 per-step screenshots still to be seen on a fresh report (no valid session available) · **Owner:** product owner · **Date:** 2026-11-30

## 1. Problem
SUP-1069 "unable to raise territory requisition" was reported from `/dashboard`. TARS:
- matched the module by the reporting page only → no module (`ModuleId` NULL), so triage got **no BRD excerpts** (no menu path, no "+ Add New", no fields);
- was told "the first step must be goto the reported route" and to replay the recorded journey first (colour palette, header click), so the plan was `goto /dashboard → click header → assertNotVisible error` and the ticket closed as **No issue found** without ever opening Territory Requisition;
- kept one final screenshot, so nobody can see what each step did.

## 2. Scenarios
- "Unable to raise territory requisition" from any page → TARS opens Territory Requisition (`/territory/requisition/territory-requisition`), clicks **+ Add New**, checks the form opens and its dropdowns load, and **stops before Save** (golden rule 6). Each step has its own screenshot on the ticket.
- A report made on the Territory Requisition page itself keeps today's behaviour (page module = named module).

## 3. Acceptance criteria
- **AC-1 Target module.** When the description names a module of the project (module-name words, typo-tolerant) and the reporting page's module is a different one or none, the named module is the **target**: its BRD excerpts go to triage and its route is the start of the plan. The ticket keeps where it was reported (route, page URL) and stores the target as its module. Ambiguous names (two modules equally) → page module as today.
- **AC-2 Plan.** The triage prompt gets the project's modules with routes and the target route. The first `goto` is the target route (or the reported route when no target). The recorded journey is replayed only when it reached the target screen; otherwise it is context only. Up to 10 steps.
- **AC-3 Write flows reproduced up to the write.** For "unable to raise/create/submit/save/approve …" the plan opens the screen and the form read-only (navigate, open the Add/Edit dialog, assert it is visible, check dropdowns/fields load, assert no error) and never clicks Save/Submit/Approve/Delete/Confirm (the runner already refuses those). Such tickets stay `WriteDestructive`: the pre-write steps run first; if they fail, the ticket is a reproduced read-only bug (form/dropdowns broken) with evidence; if they pass, it goes the existing write-bug way (developer confirms) with the evidence attached and the email says the final Save was deliberately not replayed.
- **AC-4 Screenshot per step.** The runner takes a screenshot after every step (and on a failing step), stored under `wwwroot/screenshots`, and records per step: index, action, target, outcome (passed / failed / skipped / blocked write), note, duration, screenshot URL — `VerificationRuns.StepsJson`. The final full-page screenshot stays.
- **AC-5 Ticket screen.** Each verification run shows a numbered step list with outcome pills and screenshot thumbnails (click → full size); loading/empty states; light + dark; 1366/375.
- **AC-6** SUP-1069, re-run: plan starts at the Territory Requisition route, opens "+ Add New", per-step screenshots shown; no Save clicked.

## 4. Ticket lifecycle impact
None new: write tickets whose pre-write check fails become read-only "bug reproduced"; others follow the existing write flow.

## 5. API contract
`GET /api/tickets/{code}`: `verificationRuns[].steps[]` `{ index, action, target, outcome, note, durationMs, screenshotUrl }` (additive).

## 6. Data
`VerificationRuns.StepsJson NVARCHAR(MAX) NULL` (idempotent). No secrets: targets are selectors/URLs; typed values are not stored (fills shown as `[typed N chars]`).

## 7. UI
TARS ticket detail → Verification runs: step timeline with thumbnails. Sushi tokens.

## 8. Emails & AI
No new touchpoint (triage prompt changes). Write-bug email mentions the read-only pre-check and that Save was not replayed.

## 9. Security & safety
Golden rule 6 unchanged and enforced in the runner: no write control is clicked. Screenshots may show HRMS data the reporter's session can see — same as today's final screenshot; stored only in TARS's `wwwroot/screenshots`.

## 10. Out of scope
Actually submitting forms in the HRMS (never). A sandbox/UAT write mode.

## 11. Verification
Unit tests (target-module matching, step log); `dotnet build`, `npm run build`; re-run SUP-1069 and open its ticket page (1366/375, light/dark).
