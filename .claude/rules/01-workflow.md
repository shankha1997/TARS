# Workflow & Communication Rules

## Spec Before Code (SDD)
- **Rule:** Behaviour comes from a spec. A new feature or a changed behaviour gets a spec file in `docs/sdd/specs/` (copy `_TEMPLATE.md`) and, if it touches the API, a row in `docs/sdd/API.md` *before* any code. Small fixes (a typo, one wrong style) need no spec.
- **Example:** "Let leads reassign a ticket" → write `docs/sdd/specs/ticket-reassign.md` (problem, acceptance criteria, API change, UI states), add `PATCH /api/tickets/{code}/assignee` to `docs/sdd/API.md`, get approval, then code.

## Plan Before Editing Many Files
- **Rule:** Before changing more than one file, list the files, the contract/data changes and how you will verify. Wait for "GO". One-file fixes do not need a plan.
- **Example:** Adding a ticket filter: `tickets-page.component.ts`, `api.service.ts`, `TicketsController.cs`, `TicketRepository.cs`, `docs/sdd/API.md` → wait for GO.

## Ask When in Doubt
- **Rule:** If requirements, statuses, emails or permissions are ambiguous, ask one question at a time. If `docs/` already answers it, follow `docs/` and say which file.
- **Example:** "Should a WontFix ticket email the reporter?" `docs/FLOW_AND_UX_PLAN.md` §4 does not say, so ask; do not guess.

## Small Steps
- **Rule:** One change at a time, small diffs, no drive-by refactors or renames. Bundled requests: do the first, list the rest as follow-ups.

## Report Honestly
- **Rule:** Say which commands you ran and what they printed. Never say "works", "passes" or "verified" for something you did not run or open. Say what you could not check.
- **Example:** "`npm run build` passed. I opened /tickets in the browser at 1366px and 375px in both themes. I did not test sending real email."

## Record the Change
- **Rule:** After a change, update `docs/sdd/TASKS.md` (tick only after the checks pass), `docs/sdd/DECISIONS.md` for judgment calls and `docs/sdd/CHANGELOG.md`. Update `CLAUDE.md` when a convention changes.
