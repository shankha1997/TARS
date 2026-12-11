---
name: tars-feature
description: Build a TARS feature the spec-driven way (SDD) - spec, contract, plan, code, verify, record. Use only when the user explicitly asks to build or change a feature in TARS (for example "/tars-feature ticket reassignment"). Not for one-line fixes.
argument-hint: <feature in a few words, e.g. "lead can reassign a ticket">
disable-model-invocation: true
---

# tars-feature — spec-driven feature recipe

Sequence from the course: idea → spec (PRD) → API contract → plan → code → tests/checks → human review. One feature per run.

## When to use this skill
- A new screen, workflow step, email, triage rule or API capability.
- A change to existing behaviour (statuses, who gets emailed, what Playwright does).

## Instructions
1. **Read first:** `CLAUDE.md`, `docs/sdd/SPEC.md`, `docs/FLOW_AND_UX_PLAN.md`, the matching `.claude/rules/*` file, and `docs/sdd/API.md` for the area.
2. **Write the spec:** copy `docs/sdd/specs/_TEMPLATE.md` to `docs/sdd/specs/<kebab-name>.md`. Fill problem, users, acceptance criteria (Given/When/Then), ticket-state changes, API changes, UI states (loading/empty/error, light/dark, 375px), emails, out of scope, open questions. Mark guesses as **Assumption:**.
3. **Stop for approval** of the spec. Ask open questions one at a time.
4. **Contract:** add or change rows in `docs/sdd/API.md` (method, path, request, response, status codes). If the ticket state machine changes, update `docs/FLOW_AND_UX_PLAN.md` §4.
5. **Plan:** list files to touch (backend controller/service/repository, `database/schema.sql` if needed, `core/api.service.ts`, `core/models.ts`, components) and how you will verify. Add the tasks to `docs/sdd/TASKS.md`. Wait for GO.
6. **Build** in small steps, backend first, then frontend. Follow `.claude/rules/03`–`05`.
7. **Verify:** `dotnet build backend/Tars.Api`, `npm run build` in `frontend/tars-ui`, then run the `tars-ui-check` skill on every touched screen. Use the `tars-sql` MCP server to confirm data landed as expected.
8. **Record:** tick `docs/sdd/TASKS.md`, add `docs/sdd/DECISIONS.md` rows for judgment calls, a `docs/sdd/CHANGELOG.md` line, and set the spec's status to Done.
9. **Offer reviews:** `code-reviewer` always; `security-reviewer` when auth, tokens, emails, Playwright or secrets are involved.

## Report
- Spec file and acceptance criteria status (met / not met / not checked).
- Commands run and their results; screens checked (sizes, themes).
- Follow-ups.
