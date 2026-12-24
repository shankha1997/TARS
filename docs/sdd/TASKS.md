# TASKS.md — checklist

Tick a box only after the checks named in `.claude/rules/02-guardrails.md` pass. Resume from the first unticked task.

## README graphics match the app icon (2026-12-24)
- [x] Clean `tars-logo.png` (no Gemini watermark, transparent background, full-size crop)
- [x] Restyle `docs/readme/*.svg` around the icon; rendered on light and dark
- [ ] Look at the README on github.com after the push

## Open-source voice agent (2026-12-22, spec `specs/open-source-voice-agent.md`)
- [x] One public endpoint `/chat/stream`; `/chat` and `/health` removed; studio routes loopback-only (`StudioAccessMiddleware`)
- [x] `voice: true` → `audio` / `audio_error` after `done`; Voice toggle in the Playground
- [x] `GET/PUT/DELETE /api/settings/supabase`, `POST …/validate`; `/setup` page validates each key before saving
- [x] Clay Lab design system, `app-clay-art`, `app-atom-agent`; every page checked at 1366 px and 375 px
- [x] Copy Key on a key this install cannot decrypt: explanation and "Create new key" instead of an error toast
- [ ] Install the schema into a new, empty Supabase project from `/setup` (needs a throwaway project)
- [x] MIT `LICENSE` added (owner chose MIT)

## Answer narration: ElevenLabs voice + step images (2026-12-22, spec `specs/answer-narration.md`)
- [x] `ElevenLabsOptions` + `ELEVENLABS_*` env mapping; `ElevenLabsClient` (with-timestamps, no new packages); `NarrationScript` + `NarrationService` (cache, 5,000-char cap); `POST /api/chat/narration`; `voiceEnabled` on the dashboard summary
- [x] `app-answer-player` (step images timed to the voice, subtitles, seek bar with step markers) and Listen button on `app-chat-message-card` (Playground + History)
- [x] `dotnet test` 159/159 (10 new); `npm run build` passed; `ng test` 48/49 (only the old playground "Auto" spec fails); live API: `voiceEnabled:false`, 503 without key, 400 for messageId 0; browser with a patched response: images switch per step, dark + light, 1366px and 343px
- [x] Live check with a real `ELEVENLABS_API_KEY`: contract-renewal answer → 200 in 4.4 s, 166 s MP3, 14 timed segments; replay 0.03 s (cache); screenshots switch at steps 3, 5, 8 in the browser
- [x] Default voice switched to premade "George" (free plan rejects library voices such as "Rachel" with HTTP 402); stage previews the first upcoming screenshot instead of staying blank

## ElevenLabs key in AI Settings (2026-12-22, spec `specs/answer-narration.md` AC-8)
- [x] `VoiceSettingsService` (DPAPI, row `provider = ElevenLabs` in `ai_provider_settings`, Settings key wins over `.env`); `GET/PUT /api/settings/voice`, `POST /api/settings/voice/validate` (2-char TTS); client takes the key per call; `voiceEnabled` follows the saved key without restart
- [x] `app-voice-key-card` on AI Settings (masked key, source chip, Save & Validate / Test Connection, Clear Key, unreadable-key warning)
- [x] Toasts given a plain-string message now show it instead of "Something went wrong" (`errorMessage`; also fixes the Gemini and pgvector check toasts)
- [x] `dotnet test` 164/164 (5 new `VoiceSettingsTests`); `npm run build` passed; `ng test` 53/54 (old playground "Auto" spec); browser: `.env` key shown, Test Connection → Validated; a rejected key (401) was not saved; 343px light, no overflow
- [ ] Save a key from the card with a real key (owner) and check it survives an API restart

## Knowledge Base "Delete all" + upload progress bar (2026-12-22, spec `specs/kb-bulk-delete.md` AC-6)
- [x] "Delete all" button on `/knowledge` reusing the bulk-delete flow; cancel restores the selection
- [x] Upload progress bar: switch HttpClient to `withXhr()` (the fetch backend has no upload progress)
- [x] `npm run build` passed; knowledge-page spec 4/4; browser: confirm/cancel, throwaway upload shows 0 → 100 %, 343px light
- [ ] Fix `playground-page.component.spec.ts` expecting "Gemini 3.8 Flash" now that Auto is the default

## Auto model choice (2026-12-15, spec `specs/auto-model.md`)
- [x] `AutoModelRouter` (Domain) + `ChatRagService` routing for `modelOverride: "auto"`, skipping cooldown / <10 % RPD models
- [x] Picker "Auto" row; Playground default (new + resumed chats) is Auto; footer shows `Auto · <model>`
- [x] `dotnet test` 149/149 (`AutoModelRouterTests`); `npm run build` passed; Playground HRMS: simple → Lite, compare → Hydrogen (logged), dark + light at 1366px
- [x] Auto also picks effort (Simple→Fast, Normal→Balanced, Hard→Deep, before retrieval); picker disables Effort while Auto is selected
- [x] `dotnet test` 149/149; `npm run build` passed; Playground: Effort disabled under Auto, back on for 3.8 Flash; log `mode Fast` + Lite for a lookup, `mode Deep` + Hydrogen for a comparison; dark + light at 1366px
- [ ] Run the updated `model-effort-picker.component.spec.ts` (`vitest` / `jsdom` not installed); check picker at 375px

## Chat retrieval falls back to lexical search on Supabase (2026-12-15, bug fix, no spec)
- [x] Root cause: `EMAXCONNSESSION` (Supabase Session Pooler, 15 clients) during parallel pgvector queries -> pgvector retrieval threw, chat fell back to SQL lexical search (score 0.113, Out of Scope)
- [x] Cap the Npgsql pool at 5 in `DbConnectionFactory` unless `Maximum Pool Size` is set in `CONNECTION_STRING`; `DbConnectionFactoryTests` added
- [x] `dotnet build` passed, `dotnet test` 139/139; Chat Playground on HRMS: three on-roll/transfer questions grounded with citations (0.702, 0.804, 0.789)
- [ ] Find what else holds Supabase session slots (only 6 of 15 were this machine's) or move `CONNECTION_STRING` to the transaction pooler (port 6543)

## Knowledge Base bulk delete (2026-12-15, spec `specs/kb-bulk-delete.md`)
- [x] Select all / per-row checkboxes and "Delete selected (N)" on `/knowledge` (frontend only, reuses single-delete endpoint)
- [x] `npm run build` passed; bulk delete of 2 throwaway files verified in the browser (UI + API empty after), dark + light, ~375px card width
- [x] Run the new `knowledge-page.component.spec.ts` case (passed 2026-12-22 after `npm install`)

## Supabase Migration (PostgreSQL + pgvector + Storage) (2026-12-15, spec `specs/supabase-migration.md`)
- [x] Spec approved (`docs/sdd/specs/supabase-migration.md`) and `Npgsql` `9.0.5` added (`Microsoft.Data.SqlClient` removed)
- [x] `database/supabase/001_schema.sql` applied to Supabase (`xqafsztbdecamwaohsnn`): `extensions.vector` (`0.8.2`), 10 RLS-protected `public` tables, HNSW cosine indexes (`gemini_vec`, `mock_vec`), private Storage buckets (`tars-files`, `tars-images`)
- [x] Removed SQL Server scripts, `tools/mcp/tars-sql/`, `TvpParameters.cs`, Qdrant Cloud client/settings, and `.mcp.json`
- [x] Rewrote all 10 repositories for `Npgsql` + Dapper, added `SupabaseStorageService`, `PgVectorService`, `PgVectorSyncService`, `PgVectorStartupService`
- [x] Updated `Tars.Api` controllers and Angular UI (`settings`, `dashboard`, `sidebar`, `knowledge`, `projects`, `chat-message-card`)
- [x] `dotnet build` (0 warnings/errors), `dotnet test` (137/137 passed), Angular `npm run build` & `npm test` (28 files / 38 tests passed)
- [x] Live API smoke test against Supabase `xqafsztbdecamwaohsnn` passed (Postgres + `pgvector` + private Storage upload/download/delete + analytics + chat history)
- [ ] Restart running `Tars.Api` on `:5055` from updated build and spot-check touched UI routes in browser

## Phase 2 — Ethan identity & AI-driven setup (2026-11-28)
- [x] Remove the superseded root `SupportAgent.Api/` copy and old `database/schema_and_seed.sql` (sent to the Recycle Bin)
- [x] Move `demo-assets/sample-hrms-leave-brd.md` to `docs/samples/`
- [x] Ethan logo (`frontend/support-agent-ui/public/ethan-logo.svg`, favicon.ico, 48px PNG, `docs/brand/`)
- [x] Sushi design tokens, light + dark theme, theme toggle, DM Sans
- [x] Shell: one scroll container, themed slim scrollbars everywhere
- [x] UI glitch fixes found in the browser (see CHANGELOG 2026-11-28)
- [x] `npm run build` passes; API compiles (`dotnet build -o <temp>`)
- [x] CLAUDE.md, `.claude/rules`, hooks, skills, subagents
- [x] `ethan-sql` MCP server + `database/mcp-reader.sql`; smoke-tested
- [x] SDD (`docs/sdd`) and ADD (`docs/add`) documents
- [x] Rename folders/namespace: `backend/Ethan.Api` (namespace `Ethan.Api`, `Ethan.Api.csproj`) and `frontend/ethan-ui` (Angular project `ethan-ui`). DB name and Data Protection names unchanged on purpose
- [x] Delete regenerable build output (`bin`, `obj`, `dist`, `.angular`)
- [x] Move secrets from `appsettings.json` to `dotnet user-secrets` (Gemini key, Gmail address + app password, HMAC secret); `appsettings.json` now safe to commit
- [ ] Rotate the Gemini key and Gmail app password (values were shown in a Claude Code session on 2026-11-28), and replace the placeholder `App:HmacSecret` with a random 32+ char value
- [ ] Fail fast at startup when `App:HmacSecret` is empty or shorter than 32 chars (today an empty key still signs links)
- [ ] Restyle HTML emails (`Services/EmailService.cs`) with the Sushi palette

## BRD reader from D:\Reader (2026-11-28, spec `specs/brd-reader.md`)
- [x] Spec approved (OCR yes, image descriptions later)
- [x] Schema: `ModuleDocChunks.StartPage/EndPage`, `ProjectModules.BrdPageCount/BrdOcrPages` (applied)
- [x] `Services/Brd/`: normaliser, boundaries, section-aware chunker, PDF reader, quality detectors, DOCX reader, text reader, signature check, orchestrator
- [x] Gemini OCR touchpoint (`GeminiClientService.OcrPdfPagesAsync`)
- [x] Modules UI: pages/OCR pills, page numbers in the chunk drawer, upload toast + warnings
- [x] Offline harness 26/26, live uploads (DOCX, PDF, scanned PDF with real OCR, fake PDF → 400), browser 1366/375 light/dark
- [ ] Upload the real Leave Apply BRD (no module has an indexed BRD yet; older chunks would keep working without pages)
- [ ] Later spec: describe images/wireframes inside BRDs (Reader's ImageCaptioning)

## Help assistant in the HRMS support window (2026-11-28, spec `specs/process-guide.md`)
- [x] Spec approved (AI answer, whole-project scope, question log)
- [x] `KnowledgeQueries` table (applied); `POST /api/hrms/knowledge/ask` with gate, grounded answer, mock fallback, 20/min rate limit
- [x] Gemini: daily-quota 429s park the model for 15 min; answers use flash-lite first with a 25 s budget
- [x] Kit widget: opens on the assistant, "Report a bug" button, "Still stuck? Report a bug" hand-off (strict ngc check passes)
- [x] Owner change: no assistant inside Ethan (tester card removed; endpoint documented on HRMS API & Kit)
- [x] HRMS prompt: `docs/HRMS_PROCESS_GUIDE_PROMPT.md`
- [ ] Apply the prompt in `D:\BERGER.HRMS\Berger.HRMS.fe.Angular` and test there
- [ ] In Ethan, add modules + BRDs under project **BERGER_HRMS** (the HRMS sends that code; it has no modules yet), e.g. Territory Requisition
- [ ] Later: page to browse `KnowledgeQueries` (questions answered / out of scope) to find BRD gaps

## Phase 3 — Hardening
- [ ] `git init` + `.gitignore` check + first commit
- [ ] Admin UI sign-in (spec first)
- [ ] API integration tests for the ticket state machine (needs approval for xUnit)
- [ ] UI smoke test of every route at 375/1366 in both themes (needs approval for a test runner)

## Help assistant answers cut off (2026-11-28)
- [x] Live model answers even when a BRD was embedded with mock vectors (`KnowledgeService`)
- [x] Passage fallback shows the whole section, no 700-char cut
- [x] Chat answers: no 10 s retry wait, lite models first, 10 s per model (measured 1.4–1.9 s incl. fallback)
- [x] `dotnet build -o <temp>` passes; asked the real question on a test instance (live + offline)
- [x] Territory Requisition's current BRD re-embedded with Gemini (the 12:24 upload had fallen back to keyword vectors; SOP.pdf is no longer the current file)
- [ ] Re-upload still falls back to keyword vectors for the whole file when Gemini embedding fails once
- [ ] Warn more visibly in the Modules screen when an upload fell back to mock embeddings

## Help assistant answers cluster questions from Territory Requisition (2026-11-28)
- [x] Per-space retrieval in `KnowledgeService`: query embedded once per vector space, each chunk scored in its own space, ranked by scaled margin above its gate
- [x] Spec `process-guide.md` §7 steps 3–4 updated
- [x] `dotnet build -o <temp>` passes; four questions asked on a test instance (:5065), results checked in `KnowledgeQueries` 71–74
- [ ] Follow-up: log `mode` truthfully for answered queries (today always `gemini` when the model wrote it)
- [ ] Follow-up: answer prompt declines when the excerpts are about a different subject than the question

## Help assistant tolerates typos (2026-11-28, spec `specs/process-guide.md` AC-12)
- [x] `Services/QuerySpelling.cs`: unknown words (5+ chars) corrected to the closest word in the project's BRD/PRD text (≤ 1 edit up to 8 chars, ≤ 2 above)
- [x] `KnowledgeService` searches with the corrected text and gives the model the corrected question; the log keeps it as typed
- [x] Spec `process-guide.md` AC-12 + §7 step 3 updated
- [x] Same typo tolerance for ticket triage retrieval (`RagDocumentService`, spec `brd-reader.md` AC-11)
- [x] `dotnet build -o <temp>` passes; API on :5055 restarted; `KnowledgeQueries` 103–118: Territory Requisition question answered 12/12 (typo and correct, both pages, 3 runs each), off-topic and injection refused; triage retrieval checked with a scratch harness against modules 4 and 15
- [x] Checked for wrong corrections: 3 of 30 correctly spelled questions had a word changed, all to another form of the same word (submit→submits, steps→step, structure→structured)

## Designed BRD and PRD PDFs (2026-11-28)
- [x] HTML sources + Sushi print stylesheet in `docs/print/`, build script with overflow check
- [x] `docs/Ethan-BRD.pdf` and `docs/Ethan-PRD.pdf` rendered and checked page by page
- [ ] Fill approver names on the BRD sign-off page; replace the illustrative value-model volumes with real support-desk numbers
- [ ] Re-run `bash docs/print/build.sh` (and refresh screenshots/figures) after the next release

## Report names the right screen + evidence rules (2026-11-28, spec `specs/report-context-and-evidence.md`, fixes SUP-1023)
- [x] `GET /api/hrms/modules` (names + route patterns only); kit module picker ("Not this page? Change")
- [x] Kit: `routeProvider`, `pageHintHeader` (`Menu_url`) fallback for generic routes, `contextProvider` (screen title, breadcrumb, open dialogs with `openedBy`)
- [x] `SupportTickets.PageContextJson` (applied); sanitised at intake; "Reported inside" row on ticket detail
- [x] Triage prompt: vague reports get a health check only; dialog reports click the recorded "by clicking" control, never guess from the dialog title
- [x] Runner: empty list on a vague report is a note, not a failure; write-like clicks skipped; a failed click/fill → inconclusive, not "reproduced"; host-mismatch note
- [x] E2E vs mock HRMS: offline suite and live Gemini suite 13/13 (dialog plan clicks "+ Add New", Save never pressed)
- [x] HRMS prompts: `docs/HRMS_REPORT_ISSUE_PROMPT.md` §5b, `docs/HRMS_MODAL_CONTEXT_PROMPT.md`
- [ ] Copy the updated `support-header-widget.component.ts` into the HRMS and apply `HRMS_MODAL_CONTEXT_PROMPT.md` there
- [ ] Re-run SUP-1023 on the restarted API (needs the HRMS to send `pageContext`)
- [ ] BERGER_HRMS Base URL says :4300 but reports come from :4200 — owner to confirm and update
- [ ] Widget styles are 6.65 kB, over the 4 kB component budget (warning only)

## BRD upload log on Modules & BRDs (2026-11-28, spec `specs/brd-upload-log.md`)
- [x] `BrdUploads` table + one-time backfill from `ProjectModules` (applied: 2 rows)
- [x] Every upload attempt logged (Indexed with pages/OCR/chunks/embedding mode/warnings, or Failed with the reason); log-write failure never fails the upload
- [x] `GET /api/projects/{projectId}/brd-uploads?moduleId=`
- [x] "Upload history" card: module filter, Mock/Gemini pill, Current/Replaced/Failed, stacked rows below 720 px
- [x] API test on :5058 (10/10: 3 indexed, 2 failed, current/replaced, filter, 404); browser 1366/375 light/dark
- [ ] Restart the API on :5055 so the screen gets the new endpoint (until then the card shows a load-error toast)

## Reports about the support window itself (2026-11-28, spec `specs/support-tool-issues.md`, fixes SUP-1043)
- [x] Gemini key stored in user-secrets (live answer verified on a test instance)
- [x] Triage prompt reads the screenshot first; new triage type `SupportTool` → status `SupportToolIssue` (terminal), no HRMS replay, no developer email, reporter told to retry
- [x] "Support service restarted at HH:mm UTC, N min before this report" in the prompt and the Support window check run
- [x] Offline rules: support-window wording → SupportTool; "stuck" only counts right after a restart; vague report + unread screenshot → NeedsMoreInfo, not No issue found
- [x] UI: status/triage labels, "Support window check · Not replayed" run, Actions note, stepper track
- [x] Kit: 60 s timeout on Submit with a "NOT sent" message; HRMS prompt §5c + acceptance 10
- [x] Tests: offline 6/6, live Gemini 7/7; SUP-1043 re-run → SupportToolIssue from the screenshot alone; browser 1366/375, light/dark
- [ ] Restart the API on :5055 (Neemo) and remove the empty `Gemini__ApiKey` environment variable there if it is set
- [x] Apply HRMS prompt §5c in `D:\BERGER.HRMS` (its own widget copy had no submit timeout): 60 s timeout + "NOT sent" messages, after SUP-1055. Seen in the browser after a dev-server restart (timeout at ~60 s and unreachable case)
- [x] Support-window tickets also get a read-only page check (spec AC-1a–d, owner GO 2026-11-28 after SUP-1055): pass → SupportToolIssue; fail → Bug/AwaitingFix + developer email; inconclusive → SupportToolIssue with a note. `dotnet build` + `npm run build` pass; SUP-1055 re-run → inconclusive branch; Actions note checked at 1366/375, light/dark
- [ ] Test the pass and fail branches end to end (needs a page the agent can open: a reporter session, a BERGER_HRMS test login, or a temporary mock-HRMS project — the mock run was held for the owner because the fail case emails the team lead)
- [ ] Set a Playwright test login for BERGER_HRMS in Project Master (owner): without it and without a shared reporter session, every page check on it is inconclusive
- [ ] HRMS dev server: after long `ng serve` sessions with many edits, hot-swapped components can stop redrawing (widget stuck on "Sending…" with the state already updated). Restart `ng serve` when that happens; decide whether to run it with `--no-hmr`
- [ ] `gemini-3.8-flash` times out (90 s) or is out of daily quota during triage; consider making `gemini-3.6-flash` the triage model

## User journey + full web storage (2026-11-28, spec `specs/user-journey-and-full-storage.md`, fixes SUP-1060)
- [x] Spec + `API.md` rows (`userJourney[]` on intake and ticket detail; snapshot sent even without a token, 1 MB / 4 MB caps)
- [x] Schema: `SupportTickets.UserJourneyJson` (applied to SupportAgentDb)
- [x] API: journey sanitised and stored; snapshot caps raised; token found in the snapshot when the widget and calls have none; request limit 30 MB
- [x] `JourneyAnalyzer`: read-only replay steps, failed-write detection (journey, or a failing write-named endpoint the report talks about), prompt lines
- [x] Triage: journey + replay + failed write in the prompt; guard forces `WriteDestructive` on a failed write; read-only plan = journey replay first + only the model's assertions (model clicks dropped); replay clicks have a text fallback selector
- [x] Write-bug handler picks the failed write call (not the list refresh) and notes calls that failed with it ("API probably unreachable")
- [x] Kit: journey recorder in `SupportBufferService`, consent box always shown, full snapshot + `userJourney` on submit, INTEGRATION.md
- [x] Ethan UI: "User journey" card on the ticket screen
- [x] Checks: `dotnet build -o <temp>` OK; offline analyser harness 10/10 (incl. SUP-1060's real calls → ApproveRejectLeave); kit `tsc --strict` clean; `npm run build` OK; card checked at 1366/375 px, light/dark, with a sample journey injected in the page (no ticket changed)
- [ ] Apply `docs/HRMS_JOURNEY_AND_STORAGE_PROMPT.md` in `D:\BERGER.HRMS` (its widget copy sends no snapshot and records no journey)
- [ ] Restart the API on :5055 so intake stores journeys and triage uses them
- [ ] Re-run SUP-1060 (expected: Bug / WriteDestructive, `ApproveRejectLeave` cURL to developers; this sends real emails)
- [ ] End-to-end with a real HRMS report once the HRMS change lands

## Re-run marked a fixed page "Inconclusive" (2026-11-28, spec `specs/user-journey-and-full-storage.md` AC-5, fixes SUP-1063)
- [x] `JourneyAnalyzer.ReplaySteps`: dialogs the app opened by itself (no reporter action since arriving, a failing call just before, or an error-like title) and clicks inside them are not replayed
- [x] Checks: `dotnet build -o <temp>` OK; offline harness on SUP-1063's real journey → plan is `goto /masters/business/cluster` only (no popup assert, no OK click); a dialog opened by a "View" click and the click inside it are still replayed; an error popup after a failing Search (and its OK) is skipped
- [x] Runner: a comma list mixing CSS with `text=`/`role=`/`xpath=` parts is split and OR-ed (`Loc`); a selector Playwright cannot parse makes the plan broken (Inconclusive), never "issue reproduced"
- [x] Checks: splitter on 5 selectors (quotes, brackets, regex with commas); `Loc` in headless Chromium: `.swal2-popup, text=/Oops!/i` finds "Oops!" text and a swal popup, not a healthy table
- [x] API restarted on :5055; SUP-1063 re-run: first FAIL from the invalid mixed selector (sent a false "Bug reproduced" email to the team lead), then after the runner fix PASS → `NoIssueFound`; developer "Closed after re-verification" email sent; ticket screen shows all steps green

## Write-bug confirmation in strict order (2026-11-28, spec `specs/write-bug-confirmation-order.md`, unblocks SUP-1064)
- [x] Spec + `API.md` rows (`POST /reporter-confirm`, tightened `dev-confirm`, `DevConfirm`/`ReporterConfirm` runs)
- [x] API: dev confirm only for write tickets in AwaitingFix / NeedsMoreInfo / Escalated (page and "Fixed" email reply); reporter answer only in PendingUserConfirm; `POST /api/tickets/{code}/reporter-confirm`; no confirmation email when there is no reporter email; audit runs
- [x] UI: Actions card per write state (dev page → record the reporter's answer with confirm modal → closed); "No reporter email" warning; run labels/pills; dev page copy when the reporter wasn't emailed and per locked state
- [x] Checks: `dotnet build -o <temp>` OK; `npm run build` OK; API restarted on :5055; guards on SUP-1063/1064 → 409/400 with no state change; test ticket SUP-1065 (no reporter email) walked AwaitingFix → reporter answer refused → dev confirm → Still broken → Escalated → dev confirm → Works → Closed → further answers refused; trail of 5 runs in order; only 2 real emails (test bug + escalation, both to the team lead); ticket page at 1366 light + 375 dark (no overflow), dev page locked state
- [ ] Record SUP-1064's real reporter answer once the owner has it (the form is on its ticket page)
- [ ] HRMS: bind `[reporterEmail]="currentUser.email"` on the support widget (it sends the role only), so reporters get the 2-click email
- [ ] Not exercised in the browser: submitting the form through the confirm modal (tested through the API only, to avoid touching a real ticket)

## Retest false failure on a fixed dropdown (2026-11-28, fixes SUP-1066)
- [x] Runner: `assertDropdownNotEmpty` by label/value, opens custom dropdowns read-only and counts real options; control not found = Inconclusive; `net::ERR_ABORTED` not a failure
- [x] Stepper: Escalated shows "Escalated to lead" as the last step
- [x] Checks: `dotnet build -o <temp>` OK; `npm run build` OK; dropdown harness 5/5 in headless Chromium; SUP-1066 stepper at 1366 light / 375 dark
- [ ] Restart the API on :5055 and Re-run verification on SUP-1066 (expected: dropdown populated → No issue found; the team lead gets the "closed after re-verification" email)
- [x] Runner: a plan that clicks its way somewhere starts at its own `goto`, not the reporter's sub-page; label lookup waits up to 8 s for the form (SUP-1067)
- [x] SUP-1067 re-run on the restarted API (:5055): PASS → No issue found; ticket screen all green
- [x] SUP-1066 re-run: PASS → No issue found (screenshot: Region = E1-WB); the team lead got the "Closed after re-verification" email

## Help assistant accuracy — every document counts (2026-11-29, spec `specs/knowledge-accuracy.md`)
- [x] 43-question test of the HRMS help chat from the Cluster Master / Territory Requisition BRDs and SOPs (baseline: 17 wrong or missing)
- [x] Schema: `ModuleDocChunks.DocumentName` + index + backfill (applied)
- [x] Several documents per module: upload adds/replaces by file name, `DELETE /api/modules/{id}/documents`, `documents[]` on modules, per-document upload-history state
- [x] PDF heading false positives (wrapped lede, wrapped cell, off-margin column header), wrapped table rows merged into one row, sub-headings stored under their numbered parent; scratch harness 20/20
- [x] Answer prompt rules, top 8 excerpts, up to 10 steps, follow-up retrieval (alone + with previous question; module-named questions alone), section-title ranking bonus, section-family completion, document names in excerpts and sources
- [x] Document indexing waits out Gemini's per-minute embedding quota (≤ 150 s) instead of falling back to mock vectors; module row locked during document changes; 255-char file-name check
- [x] Modules & BRDs: document list + remove, chunk drawer document filter, Removed state; HRMS kit shows the document in "From:"
- [x] Re-indexed the four PDFs (BRD + SOP per module), all Gemini
- [ ] HRMS app's own widget copy (`D:\BERGER.HRMS\…\support\assistant\chat-feed.component.ts`): show `documentName` in "From:" like the kit (outside this repo)
- [x] Keyword fallback when Gemini can't embed the question (quota/outage), help assistant and triage
- [x] Checks: `dotnet build` 0 warnings; `npm run build`; kit `tsc`; PDF harness 20/20; 48-question set read answer by answer; HRMS chat in the browser; add/replace/remove document via API; Modules & BRDs 1366/375 light/dark
- [ ] After the Gemini embedding daily quota resets: re-run the question set (`F04` follow-up and the trap questions) in Gemini mode once more

## Visual Studio solution (2026-11-30)
- [x] `backend/Ethan.sln` with `Ethan.Api` and `Ethan.Api.Tests` so Visual Studio can open the API

## Help assistant: intents, actions, original documents (2026-11-30, spec `specs/assistant-intents-and-documents.md`)
- [x] Owner decisions: SQL storage, HRMS widget edit, xUnit, no HRMS write actions
- [x] Schema: `ModuleDocumentFiles`, `KnowledgeQueries.Intent` (applied)
- [x] Store originals on upload (+ vector reuse), remove with document/module; `documents[].hasFile`
- [x] Intents in the answer call + `IntentRules` / `DocumentMatcher`; `actionUnsupported`, `document`, `clarify`, `documentNotFound`, `documentUnavailable`
- [x] Signed download links + `GET /api/hrms/documents/{token}`
- [x] HRMS widget copy + kit: PDF card, candidate buttons, Try again, one silent retry; Ethan "No original" pill
- [x] `backend/Ethan.Api.Tests` 64/64; intent table 15/15; download byte-identical; HRMS chat checked in the browser
- [ ] Re-run the 48-question set and the intent table once the Gemini embedding daily quota resets (today ran in keyword-fallback mode)

## Targeted reproduction + per-step screenshots (2026-11-30, spec `specs/targeted-reproduction.md`)
- [x] Target module from the description (`ModuleNameMatcher`), its BRD and route; modules + target screen in the triage prompt; journey replay only on the reporting page; 10 steps
- [x] Write flows: read-only check up to the save, then read-bug or developer path; sessions kept until close
- [x] `VerificationRuns.StepsJson` (applied); runner screenshot + log per step; ticket page step list with thumbnails
- [x] Tests 73/73 (incl. module matcher); API + UI build; SUP-1069 re-triaged: Territory Requisition, plan `goto /territory/requisition/territory-requisition → Add New → dialog → depot/function dropdowns → no error`
- [ ] See per-step screenshots on a fresh report: SUP-1069's session was deleted by the old rule, no ticket has a valid session and Project Master has no test login

## Developer outcome "Not a code bug" (2026-11-30, spec `specs/dev-not-a-bug.md`)
- [x] `dev-confirm` `outcome: fixed|notBug`; `DevNotABugAsync` closes with note, run, reporter email
- [x] Verification page outcome choice; ticket page run label; API + UI build; page checked in the browser
- [ ] Developer submits the SUP-1069 remark on http://localhost:4300/dev-verify/SUP-1069

## Help assistant streaming (2026-11-30, spec `specs/assistant-streaming.md`)
- [x] `POST /api/hrms/knowledge/ask/stream` (SSE: status, delta, step, reset, done, error); `/ask` unchanged
- [x] Gemini `streamGenerateContent?alt=sse` for the stream only; `GuideJsonPeek` reads the half-written JSON; model text streamed only for in-scope how_to/information/clarify
- [x] Kit widget: native `fetch` stream, status line, live text and steps, reset, abort on close/destroy, `/ask` fallback on 404
- [x] Tests 79/79 (6 new); API + UI build; kit type-checked (`tsc --strict`); curl + browser fetch: first text ≈1.2–2 s, one `KnowledgeQueries` row per question
- [ ] HRMS team copies the kit change into their customised widget and checks it in the HRMS (not run here: no HRMS host in this repo)

## Rename from Ethan to TARS (2026-12-11)
- [x] Backend: `backend/Tars.sln`, `Tars.Api`, `Tars.Api.Tests`, namespaces `Tars.Api.*`, branding strings, `tars_brd_chunks`, `data-tars-dd` (kept `SupportAgentDb`, `SetApplicationName("SupportAgent")`, `SupportAgent.ReporterToken.v1`, and `UserSecretsId`)
- [x] Frontend & kit: `frontend/tars-ui` (`tars-ui`), TARS brand SVGs/PNG/ICO, `window.TARS_API_URL` + `tars.theme` (with legacy fallbacks), `hrms-integration-kit/` copy and `__tarsJourney`
- [x] Tooling & docs: `tools/mcp/tars-sql` (`tars_mcp_reader`), `docker-compose.yml` (`tars-qdrant`), `.mcp.json`, `.claude/skills/tars-*`, `README.md`, `CLAUDE.md`, `docs/`, `docs/TARS-BRD.pdf` (12p, `overflow=none`), `docs/TARS-PRD.pdf` (19p, `overflow=none`)
- [x] Verified: `dotnet test backend\Tars.sln` (103/103 passed), `npm run build` in `frontend/tars-ui` (dist built cleanly)

## Chat answer reliability and speed (2026-12-14, spec `specs/chat-answer-reliability.md`)
- [x] Low thinking on Gemini 3+ answers (not flash-lite), doubled `MaxOutputTokens`, up to four retry rounds when no model answers, stalled models skipped for 5 minutes, partial answers instead of refusals, new topic searched without the previous question
- [x] `database/schema.sql` upgrades a database whose `Projects`→`Teams` foreign key has a system-generated name; `TarsChatbotStudioDb` restored from `SupportAgentDb` on `localhost\MSSQLSERVER01`
- [x] Department Transfer SOPs uploaded; every role document contributes its steps, up to 40 steps per answer
- [x] Tests 123/123; conversation replayed through the real pipeline with a scripted Gemini
- [x] Both reported questions re-asked with a valid Gemini key (timings in the spec)
- [ ] Set the Qdrant URL and run Sync, then re-ask both questions with semantic search

## Chat follow-ups keep the conversation topic (2026-12-15)
- [x] Short follow-ups stay on the conversation's documents; test 124/124
- [ ] Re-ask the reported conversation live in the Playground

## Aurora UI redesign (2026-12-15)
- [x] Aurora tokens (light + dark), tones, hero, glass in `styles.scss`
- [x] Shell: floating dark sidebar, glass top bar, aurora panel
- [x] Dashboard, Projects, Knowledge Base, Playground, History, Settings restyled
- [x] `npm run build` passes; screens checked in the browser at 1366 px (light + dark) and 375 px
- [ ] Restyle HTML emails and the HRMS integration kit to match Aurora

## Analytics page (spec analytics-page.md)
- [x] Backend: read-only `dbo.usp_Analytics_Get` (`sp_Analytics.sql`, in `deploy-procedures.sql`, deployed twice) + `IX_ChatMessages_Created` in `schema.sql`
- [x] Backend: `GET /api/analytics` (controller, service, repository, DTOs) + `AnalyticsMath` with xUnit tests; build and tests pass
- [x] Backend: endpoint called over HTTP after the API restart (7 days: 73 requests, matches the SQL count; `days=1` hourly; `days=5` → 400)
- [x] UI: `/analytics` page, sidebar entry, palette entry, AI Settings link; `npm run build` passes; checked at 1366 px and 375 px, light + dark
- [ ] Compare per-project totals with `tars_sql_query` for a project that has usage

## Nebula Glass redesign (2026-12-15)
- [x] Nebula tokens (dark + Pearl light), glass surfaces, nebula backdrop, Sora display font
- [x] Glass icon rail (hover/keyboard expand), floating command bar, Ctrl/Cmd+K command palette
- [x] Bento dashboard; every screen restyled through shared classes
- [x] `npm run build` passes; screens checked at 1366 px (light + dark) and 375 px
- [ ] Install vitest + jsdom (needs owner approval) so `ng test` runs
- [ ] Restyle HTML emails and the HRMS integration kit to match

## UI density 80 % (2026-12-15)
- [x] Scale all SCSS px (> 1 px) and code-given sizes (icons, drawer/modal widths, skeleton gap, logo images) to 80 %
- [x] `npm run build` passes; no overflow on 7 routes at 1024 px and 375 px

## Premium Chat Playground (2026-12-15)
- [x] Floating context bar, welcome greeting, opaque composer with round send button
- [x] Message styles: gradient user bubble, avatar-gutter assistant, hover actions, step timeline
- [x] `npm run build` passes; checked at 1366 px and 375 px, light + dark
- [x] Check a live streaming answer and an out-of-scope answer by eye (2 test questions sent)
