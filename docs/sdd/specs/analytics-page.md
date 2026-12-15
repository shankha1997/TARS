# Spec: Analytics page (every usage, every attribute)

**Status:** Draft · **Owner:** studio owner · **Date:** 2026-12-15

## 1. Problem
Usage is visible only as a 4-number summary and one bar chart on AI Settings. The database already records much more: every Gemini call (operation, model, prompt/output tokens, latency, success, HTTP status, error code), every chat message (grounded or refused, refusal reason, top retrieval score, model, analysis mode, tokens, latency), every session (source, model, mode), and every upload (status, pages, OCR pages, skipped pages, chunks, embedding mode, size, warnings). The owner wants one page that shows all of it in detail.

## 2. Users & scenarios
- As the studio owner, I want to see how much each project, model and operation costs in requests and tokens, and how that changes day by day, so that I can stay inside the Gemini quota.
- As the studio owner, I want to see answer quality (grounded vs refused, why refused, retrieval scores) so that I know which projects need better documents.
- As the studio owner, I want to see failing calls with their status and error code so that I can spot outages and rate limits.

## 3. Acceptance criteria
- **AC-1** Given usage data, when I open `/analytics`, then I see a period picker (24 h, 7, 30, 90 days) and a project filter (All or one project); every section below follows them.
- **AC-2** Overview KPIs for the period, each with the change against the previous period of the same length: Gemini requests, total / prompt / output tokens, success rate, average and p95 latency, chat sessions, chat messages, grounded-answer rate, average top score, documents uploaded.
- **AC-3** Time series per day (per hour for 24 h): requests, tokens (prompt vs output stacked), errors, average latency.
- **AC-4** Activity heatmap: requests by weekday × hour of day.
- **AC-5** Breakdown tables with share bars: by model (requests, tokens, avg/p95 latency, errors, success %), by operation, by project, by HTTP status / error code.
- **AC-6** Chat quality: grounded vs refused split; refusal reasons ranked; top-score distribution in 10 buckets (0.0–1.0); by analysis mode; by source (Playground vs External API); messages-per-session distribution; average tokens and latency per answer.
- **AC-7** Knowledge: uploads by status, pages, OCR pages, skipped pages, chunks, embedding mode, average and total file size; documents, chunks and images per project.
- **AC-8** Recent failed calls (latest 50): time, project, operation, model, HTTP status, error code, latency.
- **AC-9** Loading shows skeletons; a period with no data shows an empty state per section; an API error shows a toast and keeps the filters usable.
- **AC-10** Works at 1366 px and 375 px, light and dark; tables scroll inside their card.

## 4. Ticket lifecycle impact
None.

## 5. API contract changes
Add to `docs/sdd/API.md`:

| `GET /api/analytics?days=7&projectId=` | UI | `days` one of 1, 7, 30, 90 (1 = last 24 h, hourly); optional `projectId` | `{ range, overview{ current, previous }, series[], heatmap[], byModel[], byOperation[], byProject[], byStatus[], chat{ grounded, refused, reasons[], scoreBuckets[], byMode[], bySource[], sessionLengths[], avgAnswerTokens, avgAnswerLatencyMs }, knowledge{ byStatus[], pages, ocrPages, skippedPages, chunks, byEmbeddingMode[], totalBytes, avgBytes, perProject[] }, recentErrors[] }` | 200 · 400 |

`GET /api/usage/summary` is unchanged.

## 6. Data changes
No new tables or columns. One read-only stored procedure `dbo.usp_Analytics_Get(@From, @To, @PrevFrom, @ProjectId, @Hourly)` returning one result set per section, added to `database/deploy-procedures.sql`. Two indexes if missing: `ApiUsageLogs(CreatedAt) INCLUDE (...)` and `ChatMessages(CreatedAt)`. No secret columns are read.

## 7. UI
New route `/analytics`, sidebar entry "Analytics" under Workspace, built in the current design system. Charts are inline SVG (no chart library). Sections in order: KPIs, trends, heatmap, models & operations, projects, chat quality, knowledge, recent errors. No primary button (read-only page); filters are tabs and a select. The AI Settings usage card stays and links to the page.

## 8. Emails & AI
No emails. No new AI touchpoint (no Gemini calls).

## 9. Security & safety
Read-only aggregate queries; no message content, prompts or keys are returned. Error codes are shown as stored.

## 10. Out of scope
Cost in currency, CSV export, per-user analytics (no user accounts), real-time auto-refresh.

## 11. Open questions / assumptions
- **Assumption:** times are bucketed in the server's local time zone (as the existing daily series does).
- **Assumption:** "documents uploaded" counts `BrdUploads` rows in the period, including failed ones.
- HRMS help-assistant queries (`KnowledgeQueries`) are not tracked any more (the table is dropped by `schema.sql`), so they are not on the page.

## 12. Verification plan
`dotnet build`, `dotnet test` (new test for period/previous-period maths and bucket edges); run `deploy-procedures.sql` twice; compare page totals with `tars_sql_query` counts for the same period; `npm run build`; open `/analytics` at 1366 px and 375 px, light and dark, for 24 h / 7 / 90 days and one project.
