---
name: tars-ticket-debug
description: Investigate why a TARS support ticket was triaged, reproduced or closed the way it was. Use when the user asks about a ticket code (SUP-1234), a wrong triage, a failed Playwright reproduction, a missing email or a stuck status.
argument-hint: <ticket code, e.g. SUP-1015>
---

# tars-ticket-debug — ticket investigation checklist

## When to use this skill
- "Why is SUP-1015 NoIssueFound?", "Why did nobody get an email?", "Ticket stuck in Analyzing".

## Instructions
1. **Load the ticket** with the `tars-sql` MCP tool `tars_ticket` (ticket + verification runs; credentials are masked). Never ask for or print tokens or passwords.
2. **Place it on the state machine** (`docs/FLOW_AND_UX_PLAN.md` §4): which track (Expected / Change request / Bug read-only / Bug write) and which step it stopped at.
3. **Triage questions:** was a module matched (`ModuleName`, route pattern in `ProjectModules`)? Did the module have BRD chunks (`tars_sql_query`: `SELECT COUNT(ChunkId) ...` on `ModuleDocChunks`)? Was `MockGemini` on (sidebar pill / `GET /api/dashboard/summary`)?
4. **Reproduction questions** (read-only bugs): read each `VerificationRuns.Summary`; network failures (`net::ERR_FAILED`, status 0) usually mean the HRMS or its API was unreachable from the agent machine, not a product bug. Check the screenshot paths under `wwwroot/screenshots/`.
5. **Email questions:** `Mail:Enabled=false` writes emails to `backend/Tars.Api/logs/emails/` instead of sending. With mail on, developer replies must keep `[SUP-XXXX]` in the subject.
6. **Explain** in plain words: what happened, why, and the smallest fix (config, BRD upload, route pattern, code). Do not change data in the database; suggest the UI action instead (Re-run verification, Simulate developer reply).

## Report
- Track and step, evidence (tool output excerpts without secrets), cause, suggested fix.
