# Spec: <feature name>

**Status:** Draft | Approved | In progress | Done · **Owner:** <name> · **Date:** <yyyy-mm-dd>

## 1. Problem
What hurts today, for whom, and how we know (tickets, feedback, numbers).

## 2. Users & scenarios
- As a <reporter | developer | lead | admin>, I want <…> so that <…>.

## 3. Acceptance criteria
- **AC-1** Given <state>, when <action>, then <observable result>.
- **AC-2** …
(Each criterion must be checkable in the browser, via the API, or with the `tars-sql` MCP tools.)

## 4. Ticket lifecycle impact
New/changed statuses or transitions (update `docs/FLOW_AND_UX_PLAN.md` §4), or "none".

## 5. API contract changes
Rows to add/change in `docs/sdd/API.md` (method, path, request, response, status codes), or "none".

## 6. Data changes
Tables/columns (idempotent `database/schema.sql`); secret columns → also `database/mcp-reader.sql` DENY.

## 7. UI
Screens touched; loading / empty / error states; light + dark; 375px and 1366px; which button is primary.

## 8. Emails & AI
Emails sent (who, when, links); does this add an AI touchpoint? (needs explicit approval).

## 9. Security & safety
Secrets, tokens, live-system writes, prompt injection via ticket/BRD text.

## 10. Out of scope

## 11. Open questions / assumptions
- **Assumption:** …

## 12. Verification plan
Commands, pages, MCP queries that prove each AC.
