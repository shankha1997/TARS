# PROMPTS.md — prompt library for TARS

Short prompts that work well with this repo's setup. Each names the goal, the context and how to verify.

## Plan & spec
```
/tars-feature Team leads can reassign a ticket to another team member
```
```
Read docs/sdd/SPEC.md and docs/FLOW_AND_UX_PLAN.md. Draft a spec in docs/sdd/specs/ for <idea>
using _TEMPLATE.md. Mark assumptions, list open questions, and stop for my approval. No code yet.
```

## Contract & build
```
/tars-api-endpoint GET /api/tickets?status=AwaitingFix&projectId=1
```
```
Plan only: which files change to add <x>? Include docs/sdd/API.md rows and how you'll verify. Wait for GO.
```

## UI
```
/tars-ui-check tickets — 1366 and 375, light and dark. Measure overflow, fix glitches with tokens, rebuild.
```
```
Add a loading, empty and error state to <component>. Sushi tokens only; check both themes in the browser.
```

## Debug with the database (MCP)
```
/tars-ticket-debug SUP-1015
```
```
Using the tars-sql MCP tools, how many tickets per module ended NoIssueFound this week, and what did their
verification runs say? Don't print tokens or passwords.
```

## Review
```
Use the code-reviewer subagent on my last change, then the security-reviewer if emails, tokens or Playwright changed.
```
```
Use the ui-reviewer subagent on frontend/tars-ui/src/app/features/tickets and list screens to check in the browser.
```

## Maintain
```
Update docs/sdd/TASKS.md, CHANGELOG.md and DECISIONS.md for what we just did. Say what was verified and what wasn't.
```

## Anti-patterns (don't)
- "Make it look better" with no screen, size or theme → ask for the screen and the problem.
- "Fix everything" → pick the first item, list the rest.
- Pasting secrets into chat to "configure" something → use `dotnet user-secrets` yourself.
- Asking Claude to run SQL that changes data → change `database/schema.sql` (reviewed) or use the UI.
