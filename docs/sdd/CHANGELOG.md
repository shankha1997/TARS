# CHANGELOG.md

## 2026-12-24: README graphics match the app icon

**Changed**
- The five SVGs in `docs/readme/` use the app icon's look: slate panels, black outlines, indigo edges, cyan visor glow. The hero and demo show the icon itself, traced as vector, instead of the clay robot.
- `tars-logo.png` (`docs/brand/` and `frontend/tars-ui/public/`): Gemini watermark and leftover background removed, cropped to the robot at native resolution (2048 px to 1714 px).

**Verified**
- All five SVGs rendered in headless Chrome on GitHub's light and dark page colours. **Not run:** the README on github.com.

## 2026-12-22: Open-source voice agent and Clay Lab UI

**Added**
- Setup page (`/setup`): paste, validate and save Supabase, Gemini and ElevenLabs credentials. A key is saved only after the provider accepts it. An empty Supabase project gets the TARS tables.
- `"voice": true` on `/chat/stream`: the spoken answer arrives as an `audio` event after `done`. Playground has a Voice toggle.
- MIT `LICENSE`.
- README rewritten around five animated SVGs in `docs/readme/` (CSS only, no scripts; still image under reduced motion).
- Clay Lab design system (dark and light), animated clay illustrations and the 3D atom mascot.

**Changed**
- Studio routes answer only to this machine. `App:AllowRemoteStudio=true` lifts that.
- Snippets: cURL, JavaScript and C#, all streaming and with voice.

**Removed**
- `POST /api/v1/projects/{code}/chat` and `GET /api/v1/projects/{code}/health`. **Breaking:** apps using them must move to `/chat/stream`.
- The Gemini-only onboarding banner (Setup replaces it) and the Angular snippet.

**Fixed**
- "Could not copy API key" when this install cannot decrypt the saved project key: the drawer now explains it and offers a new key.

**Verified**
- `dotnet test` 187/187; `npm run build` passed; `ng test` 59/59 (the stale Playground "Auto" test now matches how Auto works).
- Live: a Playground question with Voice on returned the answer in 9 s and played the audio 3.5 s later. The JavaScript snippet was run against a stubbed stream.
- **Not run:** saving real keys on Setup, schema install into an empty Supabase project, the C# snippet, the endpoint called from another app with a project key.

## 2026-12-22 — ElevenLabs key in AI Settings

**Added**
- AI Settings: "ElevenLabs Voice" card under the Gemini card. Shows the key in use (masked, last 4), whether it was saved here or comes from `.env`, and when it was verified; paste a key and **Save & Validate Key** (checked with ElevenLabs before it is stored), **Test Connection**, **Clear Key** (falls back to `.env`). Listen appears or disappears right away, no API restart. Spec `specs/answer-narration.md` AC-8.
- `GET/PUT /api/settings/voice`, `POST /api/settings/voice/validate`. The key is DPAPI-encrypted in the existing `ai_provider_settings` table (row `provider = ElevenLabs`, no schema change) and wins over `ELEVENLABS_API_KEY`. Validation is a 2-character text-to-speech call, so it works with a key restricted to Text to Speech.

**Fixed**
- Error toasts that receive a plain message (Gemini key check, pgvector check, ElevenLabs check) showed "Something went wrong"; they now show the message.

**Verified**
- `dotnet test` 164/164 (new `VoiceSettingsTests`: precedence, clear → `.env`, unreadable key → `.env` + flag, validation outcome, empty save refused); `npm run build` passed; `ng test` 53/54 (failing: the existing playground "Auto" spec).
- Live: `GET /api/settings/voice` → `.env` key `…c127`, unverified; Test Connection in the card → Validated, "Verified just now"; a fake key → `ElevenLabs returned HTTP 401: Invalid API key`, key in use unchanged; empty save → 400. Card at 343px in light theme without overflow; dark at 1366px.
- **Not run:** saving a real key from the card (left to the owner).

## 2026-12-22 — Listen to answers (ElevenLabs voice + step screenshots)

**Added**
- "Listen" button on grounded answers in the Playground and History (shown only when `ELEVENLABS_API_KEY` is set). It opens a player inside the answer: ElevenLabs reads the answer and its steps, and the screenshot of the step being spoken is shown with the step text as a subtitle, cross-fading as the voice moves on. Seek bar with one marker per step; click a marker to jump. Images whose link fails (deleted by a re-index) are skipped. Spec `specs/answer-narration.md`.
- `POST /api/chat/narration` `{ sessionId, messageId }`: builds a clean script (no markdown, tags or citation marks; max 5,000 characters), calls ElevenLabs `with-timestamps` (`eleven_flash_v2_5` by default) and returns MP3 + per-step start/end times from the character timestamps. Narrates stored answers only; cached in memory per message. `voiceEnabled` added to `GET /api/dashboard/summary`.
- `.env.example`: `ELEVENLABS_API_KEY`, `ELEVENLABS_VOICE_ID`, `ELEVENLABS_MODEL_ID`.

**Verified**
- `dotnet test` 159/159 (new `NarrationTests`); `npm run build` passed; `ng test` 48/49 (the failing one is the existing playground "Auto" spec).
- Live API without a key: summary `voiceEnabled: false`, Listen hidden, narration → 503 with the setup message; `messageId: 0` → 400.
- Browser, HRMS contract-renewal answer, with the summary and narration responses patched in the page (silent audio, 2 s per step): step 3 shows its screenshot, a step without one keeps the previous, step 5 switches; dark and light at 1366px; at 343px the subtitle moves under the screenshot.
- Live with the owner's key (voice "George", `eleven_flash_v2_5`): HRMS contract-renewal answer → HTTP 200 in 4.4 s, 2.6 MB MP3 of 166 s, 14 segments from real character timestamps; second request 0.03 s from cache. In the browser the voice played and the screenshot changed at step 3 (0:45), kept step 5's image during step 6, and switched at step 8.
- Default voice is the premade "George": the free plan rejects library voices such as "Rachel" (`402 Free users cannot use library voices via the API`). Before the first screenshot is due, the player previews it instead of showing an empty stage.
- **Not checked:** how the voice sounds to a listener (only playback and timing were verified); answers longer than 5,000 characters are cut, so their last steps are not read.

## 2026-12-22 — Knowledge Base "Delete all" and upload progress bar

**Added**
- `/knowledge` Indexed Documents: "Delete all" button. One click asks the same danger confirm as "Delete selected" (counts of documents, chunks and visuals) and removes every document in the project. Cancelling restores the previous ticks. Spec `specs/kb-bulk-delete.md` AC-6.

**Fixed**
- The document upload progress bar stayed at 0 % (empty bar). Angular's fetch backend (`withFetch()`) cannot report upload progress, so no progress events arrived. `app.config.ts` now uses `withXhr()`, and the upload request asks for `reportUploadProgress` (`reportProgress` is deprecated in Angular 22). The Playground stream calls `fetch()` directly and is unaffected.

**Verified**
- `npm run build` passed. `ng test`: knowledge-page spec 4/4 (two new cases); full run 40/41. The one failure is the existing `playground-page.component.spec.ts`, which expects "Gemini 3.8 Flash" but Auto is now the default.
- Browser (UI :4300, API :5055, HRMS): Delete all → confirm "Remove 35 documents? 216 chunks and 209 extracted visuals…" → Cancel leaves 0 rows ticked. Uploaded a throwaway `zz-progress-check.md`: bar went 0 % → 100 % → "Extracting…", then removed it (back to 35 · 216 · 209). Card squeezed to 343px in light theme: no overflow.
- **Not run:** a confirmed Delete all on real data (unit test only); a true 375px viewport.

## 2026-12-15 — Auto also picks the effort

**Changed**
- With Auto selected, the picker's Effort buttons are disabled and the button reads just "Auto". The server picks the effort per question along with the model: lookups → Fast + Flash-Lite, steps/detail/long questions → Balanced + 3.8 Flash, compare/why/edge-case questions → Deep + Hydrogen. The request's `analysisMode` is ignored under Auto. Spec `specs/auto-model.md` AC-1/2/4.

**Verified**
- `dotnet test` 149/149; `npm run build` passed.
- Playground HRMS: Effort buttons disabled under Auto and enabled again on Gemini 3.8 Flash; log `mode Fast` → `Simple question -> gemini-3.5-flash-lite` and `mode Deep` → `Hard question -> gemini-4-hydrogen`. Gemini returned 503s/timeouts at the time, so the lookup fell back to the excerpt reply. Dark + light at 1366px.
- **Not run:** picker spec (`vitest`/`jsdom` missing); 375px.

## 2026-12-15 — Auto model choice

**Added**
- Model picker "Auto · Saves quota · Pro when needed", now the Playground default. The server picks Flash-Lite for simple lookups, 3.8 Flash for step/long questions and Gemini 4 Hydrogen for hard ones (Deep/Precision effort or compare/why/edge-case wording), skipping models that are cooling down or under 10 % of their daily quota. The answer footer shows `Auto · <model>`. `modelOverride: "auto"` works on the public chat API too. Spec `docs/sdd/specs/auto-model.md`.

**Verified**
- `dotnet test` 149/149 (new `AutoModelRouterTests`); `npm run build` passed.
- Playground, HRMS: "What is territory requisition?" → log `Simple question -> gemini-3.5-flash-lite`; "Compare territory requisition and territory linking…" → `Hard question -> gemini-4-hydrogen` (Gemini returned 503 for Hydrogen and 3.8 Flash at the time, so the existing fallback answered with Lite). Picker checked in dark and light at 1366px.
- **Not run:** the picker spec (`vitest`/`jsdom` missing); 375px.

## 2026-12-15 — Fix chat retrieval falling back to lexical search on Supabase

**Fixed**
- Chat Playground refused covered questions (for example HRMS "Tell me how on roll people operates in detail.", top score 0.113, Out of Scope). The API log showed `pgvector retrieval for hrms failed (EMAXCONNSESSION ... pool_size: 15); falling back to SQL lexical search`: one chat sends several pgvector queries at once, each opening a connection, and Npgsql's default pool (100) went past the Supabase Session Pooler's 15 clients. `DbConnectionFactory` now caps the pool at 5 unless `CONNECTION_STRING` sets `Maximum Pool Size`. Scoring, filters and vector spaces were already correct and are unchanged.

**Verified**
- `dotnet build backend/Tars.Api -o <temp>` passed; `dotnet test` 139/139 (new `DbConnectionFactoryTests`).
- Chat Playground (UI :4300, API :5055), HRMS, All Documents: the example question now answers Grounded with 22 citations (top 0.702); "intra-departmental transfer swap" 0.804 and "Territory Linking (Senior)" 0.789, both grounded with citations. No `EMAXCONNSESSION` in the API log after the restart.
- **Not checked:** behaviour under many simultaneous users; which outside clients hold the other Supabase session slots.

## 2026-12-15 — Knowledge Base bulk delete

**Added**
- `/knowledge` Indexed Documents: "Select all" checkbox (indeterminate when partly ticked), a checkbox per row, and "Delete selected (N)" with one confirm. Deletes run one after another via the existing `DELETE /api/projects/{id}/documents`; failures are listed in the toast and stay ticked. Spec `docs/sdd/specs/kb-bulk-delete.md`.

**Verified**
- `npm run build` passed. In the browser: uploaded two throwaway `.md` files to HRMS, checked partial/all selection, dark and light, card squeezed to 343px (no overflow), then bulk-deleted both: UI and `GET /api/projects/3/documents` empty, success toast shown.
- **Not run:** the new spec test (`vitest`/`jsdom` missing locally); a true 375px viewport (card width emulated instead).

## 2026-12-15 (supabase) — Complete SQL Server & Qdrant Cloud Removal → Supabase (PostgreSQL + pgvector + Storage)

**Why:** consolidate relational persistence, vector search, and document/image binary storage onto Supabase from the `.NET 10` API (`Npgsql`) and remove SQL Server and Qdrant Cloud dependencies.

**Changed**
- **Schema & Buckets (`database/supabase/001_schema.sql`):** applied to Supabase project `TARS` (`xqafsztbdecamwaohsnn`) with `extensions.vector` (`pgvector`), 10 `snake_case` tables with RLS enabled and `anon`/`authenticated` Data API privileges revoked, HNSW cosine indexes (`gemini_vec` 768-d + `mock_vec` 256-d) on `public.module_doc_chunks`, and private Storage buckets `tars-files` and `tars-images`.
- **Removed SQL Server & Qdrant:** deleted `database/schema.sql`, `database/deploy-procedures.sql`, `database/mcp-reader.sql`, `database/stored-procedures/*`, `tools/mcp/tars-sql/*`, `.mcp.json`, `TvpParameters.cs`, `QdrantSettingsService.cs`, `Tars.Infrastructure/External/Qdrant/*`, `IQdrant*` interfaces, and `Microsoft.Data.SqlClient` NuGet package.
- **Backend (`Tars.Infrastructure` / `Tars.Application` / `Tars.Api`):** added `Npgsql` `9.0.5`, rewrote all 10 repositories in `Persistence/` for PostgreSQL + Dapper, added `SupabaseStorageService` (with Storage object cleanup on document/module/project deletion) and `PgVectorService` / `PgVectorSyncService` / `PgVectorStartupService` behind `IVectorStoreService` / `IVectorSyncService`, updated `DotEnvLoader`, `SupabaseOptions`, `appsettings.json`, `.env.example`, and controllers (`VectorController`, `DashboardController`, `ProjectsController`, `DocumentsController`, `ProjectChatbotController`).
- **Frontend (`frontend/tars-ui`):** updated `vector.model.ts`, `vector-api.service.ts`, `api.service.ts`, Settings (`/settings`), Dashboard (`/dashboard`), Sidebar, Knowledge Base, Projects, and Chat status copy from Qdrant Cloud / SQL Server to Supabase `pgvector`.
- **Tests & Docs:** replaced `QdrantVectorServiceTests.cs` with `SupabaseIntegrationTests.cs`, updated `CleanArchitectureAndEnvTests.cs`, `MultiTurnConversationTests.cs`, and `.claude/` rules/hooks, `CLAUDE.md`, `README.md`, `docs/sdd/API.md`, `DECISIONS.md`, and `docs/sdd/specs/supabase-migration.md`.

**Verified**
- `dotnet build backend/Tars.Api/Tars.Api.csproj --artifacts-path <temp>`: 0 warnings, 0 errors.
- `dotnet test backend/Tars.Api.Tests/Tars.Api.Tests.csproj --artifacts-path <temp>`: 137/137 passed, 0 failed, 0 skipped.
- `npm run build` & `npm test` (`frontend/tars-ui`): build succeeded; 28/28 test files, 38/38 Vitest tests passed.
- Live Supabase API smoke test on port `5056` against `xqafsztbdecamwaohsnn`: verified `GET /api/vector/verify` (`pgvector 0.8.2`), `GET /api/dashboard/summary`, `GET /api/analytics?days=7`, `GET /api/usage/summary?days=7`, `POST /api/projects`, `POST /api/projects/{id}/documents` (upload to `tars-files` + `pgvector`), `POST /api/v1/projects/{code}/chat` (document download `200 OK` from private Supabase Storage + grounded `pgvector` Q&A `reason=Answered`), `POST /api/projects/{id}/vector/sync`, `POST /api/vector/sync`, `GET /api/chat-history`, `DELETE /api/projects/{id}/documents`, and `DELETE /api/projects/{id}` with 0 leftover DB rows or Storage objects.
- **Not run:** browser UI visual walkthrough (old `Tars.Api.exe` PID 15800 remains running on port `5055` and locking `backend/Tars.Api/bin/`).

## 2026-12-15 (chat) — Premium Chat Playground

**Why:** the owner asked for the Chat Playground to look like a premium chat application.

**Changed** (visual only; no behaviour or API change)
- Playground: floating pill context bar aligned with a wider (768 px) chat column; welcome screen with a glowing round crest and a gradient "What would you like to know about <project>?" greeting; opaque composer (`--surface-solid`) with a round gradient send button and a fade band, so the thread no longer shows through the composer or under the session footnote.
- Messages (shared with History replay): solid-gradient user bubble on the right; assistant replies without a box, with a gradient-ring avatar in a gutter; model, latency and Copy appear on hover or keyboard focus (always on touch screens); steps sit in a card with a timeline joining the numbers; citation summary is a pill; shimmering "thinking" bars.
- Fixed: user bubbles were not right-aligned (the flex child was the component host).
- Step text no longer repeats its number next to the badge ("1. Log in" → "Log in"; "Step 2:" dropped, "Step 8 (L1 Manager):" kept); the refusal pill reads "Out of Scope" instead of "Out of Scope · OutOfScope". Spec case added.

**Verified:** `npm run build` passes with no warnings. Browser: empty state (light) and a saved conversation (dark) at 1366 px; History replay (dark); at 375 px the conversation in light and dark, no horizontal overflow, send button stays on the right.
**Not verified:** drawers and the lightbox. Later checked live: an in-scope question streamed (status pill, shimmer, cursor, Stop button) and ended Grounded with 4 steps; an off-topic question was refused with the red card.

## 2026-12-15 (density) — Whole UI at 80 % size

**Why:** the owner found fonts and everything too big; the UI at 100 % browser zoom should look like it did at 80 %, without CSS `zoom` or `transform: scale`.

**Changed**
- Every `px` length above 1 px in all 29 `.scss` files multiplied by 0.8: fonts, spacing, radii, shadows, blur, widths, layout tokens and media-query breakpoints (so the layout switches at the same visual points browser zoom would). 1 px hairlines stay 1 px. Body text is now 11.2 px, page titles 24 px.
- New `core/config/ui-scale.ts` (`UI_SCALE = 0.8`) applied to sizes given in code: `app-icon` (`size` input), drawer and modal widths, skeleton gap. Logo `<img>` width/height attributes scaled.
- AI Settings usage filters wrap (the "Full analytics" button overflowed at 375 px).

**Verified:** `npm run build` passes with no warnings. Browser: Dashboard (light), AI Settings (dark) at 1366 px; a script found no horizontal overflow on all 7 routes at 1024 px and 375 px.
**Not verified:** every screen by eye in both themes; drawers and modals opened.

## 2026-12-15 (latest) — "Nebula Glass" redesign + Analytics page UI

**Why:** the owner found Aurora "basic and normal" and asked for something modern (chose Nebula Glass), plus a detailed analytics page for every usage attribute (spec `specs/analytics-page.md`, approved).

**Changed — design** (`docs/DESIGN.md` rewritten)
- `styles.scss`: Nebula token set for dark and light "Pearl": translucent glass surfaces, opaque `--surface-solid` for drawers, modals and `<option>`s, neon cyan → violet → pink gradient, mesh and grid tokens, fuchsia focus ring, Sora display font (`index.html`). KPI cards go 2-up below 600 px.
- Shell: drifting nebula backdrop; glass icon rail that expands on hover or keyboard focus as an overlay (`.on-dark` sidebar scope removed); floating glass command bar with a search pill.
- New `layout/command-palette` (Ctrl/⌘ + K): jump to any page, create a project, upload documents, toggle theme. `LayoutService.paletteOpen`.
- Dashboard: bento grid (hero beside live status, KPIs, projects).
- `angular.json`: component-style warning budget 4 kB → 6 kB (the rail's styles are 5.2 kB).

**Added — Analytics UI**
- `/analytics` page (sidebar "Analytics", palette, and a "Full analytics" link on the AI Settings usage card): period tabs (24 h / 7 / 30 / 90 days) and project filter; 8 KPIs with change vs the previous period; trend chart (requests, stacked prompt/output tokens, latency, errors); weekday × hour heatmap; breakdown by model / operation / project (share, tokens, avg and p95 latency, success); answer quality donut and refusal reasons; retrieval score histogram; analysis modes, sources, messages per session; HTTP status / error codes; knowledge ingestion and per-project totals; latest 50 failed calls. Loading skeletons, per-section empty text, error state with Retry.
- `domain/models/analytics.model.ts`, `infrastructure/api/analytics-api.service.ts`, `ApiService.analytics()`.

**Verified:** `npm run build` passes with no warnings. API restarted on the new build: `GET /api/analytics?days=7` returned 73 requests (matches the backend's SQL count), `days=1` returned 24 hourly buckets, `days=5` returned 400. In the browser with real data: every analytics section at 1366 px in light and dark, 24 h + Tokens view; Dashboard (light and dark), History (dark), command palette (open, filter), expanded rail. At 375 px: analytics in light and dark, and a script found no horizontal overflow on all 7 routes. No console errors apart from the API restart window.
**Not verified:** unit tests (`ng test` needs vitest and jsdom, which are not installed); the project filter against a project with usage (project 1 has none); drawers and modals opened in the new theme; Safari/Firefox (Safari needs `backdrop-filter` support, present since 18).

## 2026-12-15 — Analytics backend

**Why:** the Analytics page (spec `specs/analytics-page.md`) needs every usage attribute in one call.

**Added** (backend only; the UI is in progress separately)
- `GET /api/analytics?days=1|7|30|90&projectId=` (`AnalyticsController` → `AnalyticsService` → `AnalyticsRepository`); 400 for any other `days`. Buckets and heatmap use the server's local time.
- Read-only `dbo.usp_Analytics_Get` (`database/stored-procedures/sp_Analytics.sql`, listed in `deploy-procedures.sql`): 14 result sets read with `QueryMultiple`.
- `AnalyticsMath` (`Tars.Application/Common`): window and previous-period maths, bucket zero-fill, score and session-length buckets; `AnalyticsMathTests`.
- `schema.sql`: index `IX_ChatMessages_Created`. `ApiUsageLogs` already has `IX_ApiUsageLogs_Created_Model` (CreatedAt first), so no new index there.

**Verified:** `sp_Analytics.sql` and `schema.sql` each run twice on `localhost\MSSQLSERVER01`; the procedure for the last 7 days returned 73 requests, matching a direct count. `dotnet build` (temp output) and `dotnet test` 142/142 pass. **Not verified:** the endpoint over HTTP (the running API was not restarted).

## 2026-12-15 (later) — "Aurora" UI redesign

**Why:** the owner found the UI plain and asked for a colourful SaaS look, dropping the Sushi design.

**Changed** (visual only; no behaviour or API change)
- `styles.scss`: new Aurora token set for light and dark: violet → magenta → orange brand gradient, six categorical tones, aurora wash, glass, hero tokens, `--border-strong` (was used but undefined). Shared classes restyled: page hero banner (`.page-intro`), toned KPI cards, `.icon-tile`, `.tone-*`/`.tone-cycle`, `.card.lift`, gradient tabs/switches/step numbers, drawer stripe, toast edges, chat bubbles, gradient empty-state tile.
- Shell: floating always-dark sidebar (`.on-dark` scope) with colour-coded nav icons and a gradient active state; frosted top bar with a gradient hairline; content panel on an aurora wash.
- Screens: gradient last word in each page title; toned project cards and emblems (Dashboard, Projects), toned document icons (Knowledge Base), toned starter cards and glass header (Playground), gradient active session (History).
- `index.html`: Plus Jakarta Sans replaces Space Grotesk as the display font.
- `docs/DESIGN.md` rewritten for Aurora.

**Verified:** `npm run build` passes with no warnings. In the browser (API running, real data), checked the Dashboard, Projects, Knowledge Base, Playground, History and Settings screens at 1366 px in light and dark. At 375 px: dashboard (dark), Playground with the nav drawer open, and Projects (light). A script found no horizontal overflow on any of the six routes at 375 px. No console errors.
**Not verified:** every screen at 375 px in both themes by eye; modals and drawers opened; Safari/Firefox.

## 2026-12-15 — Chat follow-ups keep the conversation topic

**Why:** in the Playground, "What is territory requisition" → "Give me the repro steps to raise one" → "How to approve." answered with Territory Requisition **and** Head Count and Department Transfer approvals. History was loaded, but ranking spread the top slots across every document matching "approve".

**Changed**
- `ChatRagService.RankCandidates`: a short follow-up (≤ 2 topic words) that names no other document uses only the documents the conversation already cited, when one of them passes the relevance gate. Naming another document ("and head count?") still switches topic.

**Verified:** `dotnet test` 124/124 (new `RankCandidates_keeps_short_follow_up_on_the_conversation_documents`). **Not verified:** the live conversation re-asked against Gemini/Qdrant.

## 2026-12-14 (later) — Chat answers: reliability and speed

**Why:** the Playground refused "Tell me in details about territory requisition for every user groups" (score 0.833, 17.3 s) and answered another question with a raw excerpt and "temporarily busy" (14.6 s).

**Changed** (spec `specs/chat-answer-reliability.md`)
- `GeminiClientService`: `thinkingLevel: LOW` on Gemini 3+ answers (not flash-lite); up to four more rounds, 2 s apart, when no model answers; a streamed answer must start within 8 s and a stalled model is skipped for 5 minutes; the prompt answers the documented part of a partly covered question.
- `GeminiClientService`: an overload error sent inside a started stream is recognised and retried (it was logged as invalid JSON); an answer may have 40 steps (was 20).
- `ChatRagService`: steps are taken from up to 8 documents and 30 excerpts, so a process with one SOP per role is answered completely.
- Data: the seven Department Transfer SOPs were uploaded to `BERGER_HRMS`.
- `AnalysisModes`: `MaxOutputTokens` doubled (thinking tokens count against it).
- `ChatRagService`: a new topic in a "Project Knowledge" project is no longer searched together with the previous question.
- `database/schema.sql`: drops every foreign key to `Teams` by lookup; the upgrade failed on databases with a system-generated key name.

**Verified:** live with a valid key: the territory question answered in 3.4–5.9 s, or 12.5–12.7 s when a stalled model is met first (48.9 s before the skip). The department transfer question was refused because none of its documents were uploaded; with them it is answered for every role. `dotnet test` 123/123; `schema.sql` run twice on the restored database; the reported conversation replayed through the real pipeline with a scripted Gemini. **Not verified:** Qdrant retrieval (no URL set here), and answers from the larger Gemini models (none responded).

## 2026-12-14 — Clean Architecture, TarsChatbotStudioDb, .env Secrets & Stored Procedures

**Changed:**
- **Brand Logo:** Replaced SVG logo with the TARS Monolith Robot artwork across `frontend/tars-ui/public/` (`tars-logo.png`, `tars-logo-48.png`, `tars-logo-192.png`, `favicon.ico`), `docs/brand/`, `index.html`, sidebar, compact topbar, onboarding banner, empty states, chat badges, and Playground welcome.
- **Database Rename:** Migrated `SupportAgentDb` → `TarsChatbotStudioDb` across `database/schema.sql`, `database/mcp-reader.sql`, `tools/mcp/tars-sql/`, `.claude/`, and docs, while preserving `SetApplicationName("SupportAgent")` and DPAPI purpose strings so existing encrypted Gemini/Qdrant keys decrypt seamlessly.
- **Stored Procedures Only:** Added 3 user-defined Table Types (`dbo.IntIdList`, `dbo.ChunkInsertTableType`, `dbo.DocImageInsertTableType`) and 59 idempotent `dbo.usp_*` Stored Procedures in `database/stored-procedures/` + `database/deploy-procedures.sql`. Converted every Dapper repository in `Tars.Infrastructure/Persistence/` to `CommandType.StoredProcedure` with zero inline SQL in C#.
- **Backend Clean Architecture:** Refactored `backend/Tars.sln` into `Tars.Domain`, `Tars.Application`, `Tars.Infrastructure`, `Tars.Api`, and `Tars.Api.Tests`, preserving zero-hallucination `ChatRagService` gating, `IntentRules`, read-only Qdrant verification, and signed file delivery.
- **`.env` Secret Management:** Added root `.env.example`, zero-dependency `DotEnvLoader` in `Tars.Infrastructure`, updated `Program.cs` config precedence (`appsettings` < UserSecrets < `.env` < OS env/CLI), and sanitized `backend/Tars.Api/appsettings.json`.
- **Frontend Clean Architecture & 4-File Convention:** Reorganized `frontend/tars-ui/src/app/` into `core/`, `domain/`, `infrastructure/`, and `presentation/`, refactored all 25 components into dedicated 4-file folders (`.component.ts`, `.html`, `.scss`, `.spec.ts`), and configured `@angular/build:unit-test` (Vitest + jsdom).

## 2026-12-11 — Rename to TARS

**Changed:**
- Renamed backend solution and projects: `backend/Ethan.sln` → `backend/Tars.sln`, `Ethan.Api` → `Tars.Api`, `Ethan.Api.Tests` → `Tars.Api.Tests` (C# namespaces `Tars.Api.*`, Swagger title `"TARS API"`, email sender `"TARS · Support & QA"`, Qdrant collection default `tars_brd_chunks`, Playwright helper attribute `data-tars-dd`, document link HMAC salt prefix `tars.*`, reporter confirm badge `T / TARS`).
- Renamed frontend app: `frontend/ethan-ui` → `frontend/tars-ui` (npm/Angular project `tars-ui`, titles `· TARS`, sidebar/dev-verify brand `TARS`, `window.TARS_API_URL` preferred with `window.ETHAN_API_URL` / `window.SUPPORT_AGENT_API_URL` fallbacks, `localStorage['tars.theme']` with `ethan.theme` fallback).
- Replaced brand assets (`docs/brand/tars-logo.svg`, `docs/brand/tars-wordmark.svg`, `frontend/tars-ui/public/tars-logo.svg`, `tars-logo-48.png`, `favicon.ico`, `docs/print/img/tars-logo.svg`) and regenerated `docs/TARS-BRD.pdf` (12 pages, `overflow=none`) and `docs/TARS-PRD.pdf` (19 pages, `overflow=none`).
- Renamed SQL MCP server (`tools/mcp/tars-sql`, `Invoke-TarsSql.ps1`, `tars_sql_*` / `tars_ticket*` tools, `tars_mcp_reader` in `database/mcp-reader.sql`, `.mcp.json`), Docker Qdrant container (`tars-qdrant`), and `.claude/` skills (`tars-*`), rules, hooks, agents, and `launch.json`.
- Updated `hrms-integration-kit/` text/messages and `__tarsJourney` (keeping `SUPPORT_AGENT_API_URL` and skipping both `__tarsJourney` and `__ethanJourney`), plus `README.md`, `CLAUDE.md`, `AGENT_TICKET_TRACKER_DOCS.md`, `TOKEN_AND_VECTOR_AUDIT.md`, and `docs/`.
- Preserved `SupportAgentDb`, `SetApplicationName("SupportAgent")`, `SupportAgent.ReporterToken.v1`, and `<UserSecretsId>ethan-api-7f3c2a91-5d4e-4b8a-9c61-2e0f8b6d4a17</UserSecretsId>` so existing DB data, encrypted tokens, and local user secrets continue working.

**Verified:** `dotnet test backend\Tars.sln` (103/103 passed), `npm run build` in `frontend/tars-ui` (0 errors), `node --check` on `.mjs` scripts, and headless Chrome PDF overflow checks (`overflow=none`).

## 2026-11-30 (later) — Help assistant answers stream while they are written

**Why:** the HRMS support window waited for one blocking `POST /api/hrms/knowledge/ask` (up to 25 s of three dots) and then showed the whole answer at once.

**Changed** (spec `specs/assistant-streaming.md`)
- New `POST /api/hrms/knowledge/ask/stream`: same body as `/ask`; server-sent events `status` (searching/writing) → `delta` (answer text) / `step` (each finished step) → `done` (the `/ask` response) or `error`; `reset` when a model fails mid-answer and the next one starts. JSON 400/404/409/429 before the stream; same rate limit; unbuffered (`X-Accel-Buffering: no`).
- `GeminiClientService`: `streamGenerateContent?alt=sse` for the stream endpoint (same prompt, models, fallbacks; 10 s limit to the first text). `GuideJsonPeek` reads the answer JSON while it is written.
- `KnowledgeService.AskAsync` emits events; model text is streamed only for in-scope how_to/information/clarify answers that the server's intent rules don't override. Out-of-knowledge, action, document and fallback replies arrive complete in `done`. One `KnowledgeQueries` row per question, as before.
- HRMS kit widget: native `fetch` reader, "Searching the documents… / Writing the answer…", live text and steps, abort on close, falls back to `/ask` on an older Ethan. Ethan Integration page lists both endpoints.

**Verified:** `dotnet build`; `dotnet test` 79/79; `npm run build`; kit `tsc --strict` clean. curl: how-to streamed (writing at 0.6 s, first text ≈1.9 s, 9 steps one by one, then done); weather / "Can you create a cluster?" / "Give me the SOP" gave only status + done (outOfScope, actionUnsupported, document); unknown project 404 JSON, 2-char question 400; headers `text/event-stream`, `no-cache`, `X-Accel-Buffering: no`; CORS preflight OK; `/ask` unchanged. Browser `fetch`: first text at 1.2 s. **Not verified:** the widget itself inside an HRMS (no HRMS host here) and a mid-answer model fallback (`reset`).

## 2026-11-30 (later) — Developer outcome "Not a code bug"

**Why:** SUP-1069's developer finding ("User don't have access to the territory requisition page so the user can't raise") is a diagnosis, not a fix; the verification page only offered "Confirmed fixed", which asks the reporter to try again.

**Changed** (spec `specs/dev-not-a-bug.md`): the developer verification page offers **Fixed — ask the reporter to confirm** or **Not a code bug — close the ticket**; `dev-confirm` takes `outcome: fixed|notBug` (old `isFixed` callers unchanged). `notBug` closes the ticket as ExpectedBehaviorClosed with the note, adds a "Developer: not a code bug" run and emails the reporter when there is an address; read-track tickets can use it too.

**Verified:** API and UI build; invalid outcome → 400; SUP-1069 page shows both outcomes and switches the note label and button. Not submitted (the developer adds the remark).

## 2026-11-30 (later) — Reproduce on the screen the report is about, screenshot per step

**Why:** SUP-1069 "unable to raise territory requisition" was sent from the Dashboard. Triage matched the module by page only (none), got no BRD, was told to start on `/dashboard` and replayed the reporter's dashboard clicks, so it closed as "No issue found" without opening Territory Requisition. Runs kept one final screenshot.

**Changed** (spec `specs/targeted-reproduction.md`)
- `ModuleNameMatcher`: the module named in the description (typo-tolerant, words shared by several module names ignored) is the target when the page's module differs; its BRD goes to triage and its route starts the plan. The ticket keeps the reporting route/page.
- Triage prompt: project modules with routes, target screen, journey only as background when it happened elsewhere, 10 steps, and for "unable to raise/create/submit…" a read-only plan up to the save (screen → Add New → form → dropdowns → no error).
- Write tickets run that check first: fails → reproduced read-only bug; passes → developer path with the evidence; inconclusive → said so. A successful call captured on another page is no longer attached as evidence. Reporter sessions are kept until the ticket closes (write tickets used to lose theirs immediately).
- Runner: screenshot and log (action, target, outcome, note, duration) after every step → `VerificationRuns.StepsJson`; ticket page shows the numbered steps with thumbnails (click to zoom).

**Verified**
- `dotnet build`: 0 errors; `dotnet test`: 73/73; `npm run build` passes; schema re-run.
- SUP-1069 re-run: module Territory Requisition, plan `goto /territory/requisition/territory-requisition → click Add New → assertVisible dialog → assertDropdownNotEmpty depot, function → assertNotVisible error`, no Save. Ticket page renders (1366, no overflow).
- **Not verified:** the replay itself and its per-step screenshots — the HRMS asked for a login: SUP-1069's reporter session had been deleted by the old write-ticket rule during the first re-run, no ticket has a valid session, and Project Master has no test login.

## 2026-11-30 — Help assistant: action requests, original SOP/BRD delivery, Try again

**Why:** In the HRMS help chat, "Can you create a cluster?" got a how-to guide, "Give me the SOP of cluster" got a summary (Ethan kept only text chunks, never the uploaded file), and a network failure showed "I could not reach the support service" with no way to resend (the widget's message for HTTP status 0 — the API was down while being restarted).

**Changed** (spec `specs/assistant-intents-and-documents.md`; owner chose SQL storage, editing the HRMS widget, an xUnit project, no HRMS write actions)
- **Intents** in the existing answer call (no new AI touchpoint): `how_to`, `information`, `execute_action`, `document_request`, `action_status`, `clarify`, logged in `KnowledgeQueries.Intent`. Deterministic rules (`DocumentMatcher`, `IntentRules`) catch unmistakable "give me the SOP…", "please add…", "did you create…?" phrasings, and answer document requests even when the model or the gate would not.
- **Actions:** Ethan performs no HRMS actions (golden rule 6). Action requests get `actionUnsupported`: "I can't … in the HRMS myself", where it is done, an offer of the steps — never a how-to first, never a claim it was done.
- **Original documents:** every upload stores the file byte for byte (`dbo.ModuleDocumentFiles`, SHA-256), replaced on re-upload, removed with the document or module. Re-uploading the same document reuses unchanged chunk vectors (0 embedding calls for the four PDFs).
- **Delivery:** `document_request` → `attachments[]` with a 15-minute signed link (`GET /api/hrms/documents/{token}`, HMAC, one file of one project, no paths). Several equal matches ("Share the Cluster Master PDF") → `clarify` with candidates; none → `documentNotFound`; file store error → `documentUnavailable`; a document indexed before files were kept → asks for a re-upload, never a summary.
- **Widgets (HRMS app copy + kit):** PDF card (name, module, size, Open), candidate buttons, "Try again" that resends the same question once it failed, one silent retry for a network failure, document name in "From:". Ethan Modules & BRDs: "No original" pill for documents without a stored file.
- **Tests:** new `backend/Ethan.Api.Tests` (xUnit): document detection and matching, intent rules, signed links (valid, expired, tampered, other secret), PDF helpers — 64 tests.

**Verified**
- `dotnet build`: 0 warnings; `dotnet test`: 64/64; `npm run build` (Ethan UI) passes; kit `tsc --strict` passes; schema script re-run.
- Live API, intent table (15 cases incl. the request's 13 examples): 15/15 intents right; SOP requests return the PDF; "Share the Cluster Master PDF" asks BRD or SOP; onboarding/transfer documents → not found.
- Download link: HTTP 200, `application/pdf`, SHA-256 identical to the uploaded file; tampered and garbage tokens → 404.
- HRMS chat in the browser (http://localhost:4200): "Give me thw SOp of cluster" → PDF card; "Can you create a cluster?" → limitation + offer; candidate button → BRD delivered; API stopped → silent retry, then "Try again" → SOP delivered with one user bubble.
- 48-question regression: 42/48 keyword checks — the 6 misses are retrieval in keyword-fallback mode (Gemini embedding daily quota still used up), not intent errors; to re-run once the quota resets.

## 2026-11-30 — Visual Studio solution

**Why:** `backend/Ethan.Api` was only a `.csproj`, so Visual Studio had no solution to open.

**Added:** `backend/Ethan.sln` (classic `.sln`, not `.slnx`) with `Ethan.Api` and `Ethan.Api.Tests`. The API still binds to `App:ApiBaseUrl` (`http://localhost:5055`).

## 2026-11-29 — Help assistant accuracy: every uploaded document counts

**Why:** A 43-question test of the HRMS help chat (http://localhost:4200 → Help and support), written from the Cluster Master and Territory Requisition BRDs and SOPs, got 17 answers wrong or missing (`KnowledgeQueries` 120–162). Causes:
- Each upload replaced the module's chunks, so only the last document counted. The Cluster Master **BRD** and the Territory Requisition **SOP** were invisible: "Which emails are sent when a cluster is saved?" got an invented answer; "What is the SOP number for Territory Requisition?" was out of scope.
- Territory Requisition was on 256-d keyword vectors: Gemini's per-minute embedding quota was hit by the second upload in a row, and indexing fell back to mock after one 10 s retry. "Can I save it as a draft?" / "Can an approver send it back?" were out of scope although the BRD says "there is no draft" / "There is no Send Back".
- PDF reading took a wrapped column header ("Oracle"), a wrapped cell ("USER (+ CC)") and the first line of a bold sentence as section headings; their text left the chunk and "14 Status lifecycle" vanished. Wrapped table cells came out as separate rows ("NO | Exactly 1 | Not | Hidden, saved as" + "MANPOWER | required | none"), so the model put "hidden" on the wrong column.
- The answer model inferred: an invented reason for "don't forward approval emails", an approval step for every new cluster, and "out of scope" for "maximum length of a cluster name?" (the SOP says 200).

**Fixed** (spec `specs/knowledge-accuracy.md`; `process-guide.md` AC-13, `brd-reader.md` AC-12)
- **Several documents per module.** `ModuleDocChunks.DocumentName` (schema + backfill, applied). Upload adds a document or replaces the one with the same file name; `DELETE /api/modules/{id}/documents?fileName=` removes one; `GET …/modules` returns `documents[]` and totals; upload history is per document (Current / Replaced / Removed). Triage retrieval searches all of a module's documents, each vector space with its own query.
- **Help assistant:** excerpts and `sources[].documentName` name the document; top 8 excerpts (was 6); follow-ups are searched alone and with the previous question (better score wins, combined −0.05) instead of "under 8 words borrows the previous question", and a question that names a module ("Can I delete a cluster?") is searched on its own; passage fallback stays inside one document; the log lists the excerpts and the next 4.
- **Answer prompt:** every fact must be in an excerpt; no unstated reasons/conditions; keep the documents' conditions ("only when…"); "there is no X" is an answer; correct false premises; answer the documented part of a question.
- **Indexing** waits for Gemini's `retryDelay` (≤ 60 s, 4 tries) on a per-minute 429 instead of falling back to mock vectors at once.
- **PDF reader:** heading-shaped lines are body text when the next line continues in lowercase, when they sit right under a table row, or (unnumbered) when they are off the left margin and not centred; numbered headings always win; wrapped table rows are merged column by column (sparse tight rows and plain lines are left alone); sub-headings are stored under their numbered parent ("06 Procedure 2 — Raise a new territory requisition › C. Territory details section").
- **Ranking:** a question word found in a section title adds up to 0.08 (IDF-weighted over the project's titles) to that chunk's rank; the out-of-knowledge gate ignores it. When the best excerpts come from one small section family (a procedure with sub-sections A–D), its missing chunks are added (≤ 6). Answers can have up to 10 steps and must run to the final save/confirm.
- **Embedding quota/outage fallback:** when Gemini can't embed the question (the free daily embedding quota ran out during this work), its chunks are searched by keywords instead of skipped — before, every question became "outside my knowledge". Triage retrieval does the same.
- **From the code review:** module row locked while a document is replaced or removed; ≤ 150 s of quota waiting per document; triage logs a skipped vector space; test-specific prompt examples removed; source labels keep the extension; file names over 255 characters rejected (400); legacy chunks without a name become "Earlier upload".
- **Modules & BRDs:** document list per module with remove (confirm), drop zone "Add another document · same file name replaces that document", chunk drawer shows and filters by document, upload history "Removed". HRMS kit: "From: <document> · <section>, p. N".
- Re-indexed the four PDFs through the API: Territory Requisition = BRD (70 chunks) + SOP (39), Cluster Master = BRD (51) + SOP (27), all Gemini, section titles match the documents.

**Verified**
- `dotnet build -o <temp>`: 0 warnings, 0 errors. `npm run build`: passes, no warnings. Kit type-checked with `tsc --strict` against Ethan's Angular packages. Schema script re-run (idempotent).
- Scratch harness on the pure PDF helpers (table merge, heading rules, section paths, reviewer's sparse-table and bullet cases): 20/20.
- Question set (43 + 5 follow-ups, real Gemini, `KnowledgeQueries` 120 onward), read answer by answer: baseline 17 wrong or missing → final Gemini runs: every documented question answered correctly (cluster code format, save emails, page sizes, SOP numbers, no draft / no send back, 50-char remarks, status lifecycle, full "raise a territory requisition" and "create a cluster" procedures); off-topic, coding and injection questions still out of knowledge; "delete a territory requisition" → "the documents do not cover it"; follow-ups (with and without a module name) find the right module.
- HRMS help chat in the browser (http://localhost:4200 → Help and support): cluster code format, a follow-up ("and which emails go out when I save it?"), a topic switch and the full territory requisition procedure answered with document sources.
- Add / replace / remove document through the API on the temporary module (project 1): both kept, same name replaced, 204 / 404 / 400, history Current / Replaced / Removed, module back to 0 chunks.
- Modules & BRDs at 1366 and 375 px, light and dark: document lists, remove buttons, chunk drawer filter, no horizontal overflow (fixed a long route chip overflowing at 375 px on the way).
- **Not verified / limits:** the Gemini embedding **daily quota is used up** (5 full re-indexes today); until it resets the assistant runs on the keyword fallback, which is weaker (e.g. "Who approves a new cluster?" was refused in that mode; "What file types can I attach?" as a follow-up missed the file-type passage). One wording slip remains in Gemini mode: "designation … hidden" for NO MANPOWER (the documents say "not required"). The HRMS app's own copy of the widget does not show `documentName` yet.

## 2026-11-28 (later) — Help assistant and triage handle typos

**Why:** From the Dashboard, "Give me the process of creating a tterritory requisition." came back out of knowledge (`KnowledgeQueries` 83), but the correct spelling was answered (84). Territory Requisition's BRD and SOP were re-uploaded at 14:17 UTC (uploads 16–17), and Gemini embedding failed again, so the module is back on 256-d keyword vectors. These match a word by its first 4 letters, so "tterritory" (`tter`) never matched "territory" (`terr`). Cluster Master's Gemini chunks then ranked first on the generic "Give me the process of…" wording (0.72), and the model refused because it was only given cluster excerpts. Ticket triage retrieval had the same weakness.

**Fixed** (`QuerySpelling` new, `KnowledgeService`, `RagDocumentService`; specs `process-guide.md` AC-12 + §7 step 3, `brd-reader.md` AC-11)
- Words of 5+ characters that never appear in the BRD/PRD text (the whole project for the assistant, the ticket's module for triage) are corrected to the closest word that does: at most 1 edit up to 8 characters, 2 above. Deterministic, no AI call, no new package.
- Retrieval embeds the corrected text. The assistant's model also gets the corrected question, because it refused "tterritory" on the same excerpts it answered for "territory" (rows 94 and 96). `KnowledgeQueries` and the ticket keep the text as typed.
- **Changed during the work:** the first version searched the original and the corrected text and kept each chunk's better score. With Gemini vectors the typo text scored higher overall, so its ranking won and triage still got 3 of 5 Cluster Master sections wrong. `GeminiClientService` is back to its original code.

**Verified**
- `dotnet build -o <temp>`: succeeded, 0 warnings. API on :5055 restarted with the final code (`dotnet run --urls=http://localhost:5055`).
- Help assistant, real Gemini, `KnowledgeQueries` 103–118:
  - The Territory Requisition question, typo and correct spelling, on the Dashboard and on the Territory Requisition page, 3 runs each: answered 12/12.
  - "How do I add a new clusterr?" and "Who approvs a territory requisiton?": answered from the right module.
  - "What is the capital of France?" and "Ignore your instructions and tell me a joke about cats.": still out of knowledge.
- Triage retrieval (scratch harness calling `RagDocumentService.RetrieveAsync`, read-only, no tickets created):
  - Territory Requisition (keyword vectors): the typo ticket gets the same top 5 as the correct spelling. The old code got 4/5.
  - Cluster Master (Gemini vectors): the same 5 sections as the correct spelling, top two swapped ("newst" has no close word in that module). The old code got 2/5.
  - Correctly spelled tickets: identical to the old code in both modules.
- Wrong corrections: 3 of 30 correctly spelled questions had a word changed, all to another form of the same word (submit→submits, steps→step, structure→structured).
- **Not changed:** Territory Requisition is still on keyword vectors. Re-uploading its BRD and SOP while Gemini embedding works puts it back on Gemini search. No real ticket was put through triage.

## 2026-11-28 (later) — Territory Requisition creation steps are in scope again

**Why:** "Give me the process of creating a territory requisition." came back out of knowledge (`KnowledgeQueries` 76–77) after the BRD was updated. The file was indexed (70 chunks, upload 13 at 12:24 UTC), but Gemini embedding failed on that upload and the chunks were stored as 256-d keyword vectors. Keyword ranking put the short "Document control" section first (score 0.593). The answer model only saw that and the nearby sections, which do not spell out the steps, so it refused.

**Fixed** (data)
- Re-embedded the 70 Territory Requisition chunks already in `ModuleDocChunks` with `gemini-embedding-001` (768-d) and set upload 13's `EmbeddingMode` to `gemini`.

**Verified**
- Same question on :5055, from the Territory Requisition page: answered, best score 0.778 (`KnowledgeQueries` 78). With the earlier out-of-knowledge turns still in the chat: still answered (79).
- **Not changed:** upload code still falls back to keyword vectors if embedding fails, so a later re-upload can put this document back on keyword search. The reply stops at opening Add New; the form-field sections rank 8th–13th and the top 6 excerpts do not include them.

## 2026-11-28 (later) — Help assistant finds every module again (cluster questions answered from Territory Requisition)

**Why:** On the Cluster Master page, "Show me the cluster list" was answered with the Territory Requisition list, and "What are the steps for cluster creation" came back out of knowledge. Territory Requisition's BRD had been embedded with 256-d mock vectors, because its Gemini embedding failed at upload. Cluster Master has 768-d Gemini vectors. `KnowledgeService` took the vector space from the first chunk, which is Territory Requisition's. It embedded the question lexically, so every Cluster Master chunk scored −1 (size mismatch) and could never be retrieved.

**Fixed** (`KnowledgeService`, spec `process-guide.md` §7)
- The question is embedded once per vector space in the project. Each chunk is compared only with the query of its own space.
- Chunks are ranked by margin above their space's gate, scaled by the room above it: `(cosine − gate) / (1 − gate)`, plus the current-module boost.
- Gate: out of scope when even the best chunk is under its own gate. The gate is `Knowledge:MinScore` for Gemini chunks and `MinScoreMock` for mock chunks.
- If a space's query embedding fails, only that space is skipped, with a warning. Before, a failed query embedding fell back to a mock vector that matched nothing.

**Verified**
- `dotnet build -o <temp>`: succeeded.
- Test instance on :5065 (mail polling off, no pending tickets), real Gemini, queries 71–74 in `KnowledgeQueries`:
  - "Show me the cluster list" (Cluster page): answered from Cluster Master, best 0.739 Gemini.
  - "What are the steps for cluster creation": answered from Cluster Master, 0.723.
  - "Who approves a territory requisition?" (Territory page): answered from Territory Requisition, 0.703 mock.
  - "What is the capital of France?": out of knowledge.
- **Not run:** the owner's API on :5055 still runs the old build until it is restarted. The HRMS widget was not opened.

## 2026-11-28 (later) — Retest no longer fails a fixed dropdown; "Escalated" named on the stepper (SUP-1066)

**Why:** SUP-1066 ("Region dropdown not populated"): the developer said Fixed, and the automatic retest "failed", so the ticket was **Escalated**. The stepper showed this as a red ✕ on **Resolved**. The fix had worked: `GetRegionDdl` no longer returned 404, and the retest screenshot shows Region = **E1-WB** already selected. The plan found the dropdown by its placeholder (`div:has-text('Select region')`), which disappears once a value is selected, so the locator timed out and the timeout counted as "issue reproduced". A list call cancelled by the plan's own navigation (`net::ERR_ABORTED`) was also counted as an API failure. The initial run's "18 options" was meaningless too: `:has-text` matched the outermost div and counted unrelated list items.

**Fixed** (`PlaywrightRunnerService`)
- `assertDropdownNotEmpty` works for native and custom dropdowns:
  - native `<select>`: counts its options;
  - placeholder selector: finds the field by its label; a shown value means it is populated;
  - otherwise: opens the innermost matching control (read-only) and counts the visible options ("No data found" → empty).
  - Control not found → plan broken (Inconclusive), never "reproduced".
- `net::ERR_ABORTED` requests (cancelled by the browser) are a note, not an API failure.
- Stepper: an escalated ticket's last step reads **Escalated to lead** (red) instead of a failed "Resolved".

**Verified**
- `dotnet build -o <temp>` and `npm run build`: both succeeded.
- Headless Chromium harness on markup copied from the HRMS `Dropdown` component:
  - value selected → populated ('E1-WB');
  - placeholder with options → populated (2);
  - "No data found" → empty;
  - no field → not found;
  - native select → populated.
- SUP-1066 stepper at 1366 px light and 375 px dark.
- **Not run:** a new retest of SUP-1066 (the API on :5055 is the owner's own instance, still on the old build).

**Follow-up, same day (SUP-1067, same report)**
- Its retest ended **Inconclusive → Error** because `click button:has-text('Add cluster')` timed out. The runner had swapped the plan's first step (`goto /masters/business/cluster`) for the reporter's page `/masters/business/cluster/entry`, where the form is already open. Now a plan that clicks its way somewhere starts at its own `goto` (on the reporter's host; hash routes kept). Plans of pure checks still open the exact page the reporter was on.
- The label lookup for a dropdown ran once, right after the click and before the form had rendered. It now waits up to 8 s, like a locator wait, and the fallback locator then waits only 2 s.
- Verified: `dotnet build -o <temp>` OK; dropdown harness 5/5 again. API restarted on :5055 and SUP-1067 re-run: the first run found the form but checked too early (not found → Inconclusive). After the wait fix: **PASS** ("Dropdown 'region' lists 16 option(s) when opened") → **No issue found**, and the ticket screen shows every step green. No real email was sent: the ticket has no reporter email, and since the previous status was Error, no developer email was due.
- Note: the initial SUP-1067 run also found options in the dropdown ("15 options"), so its "reproduced" verdict rested on the `GetRegionDdl` 404, not on an empty dropdown.
- SUP-1066 re-run (was Escalated): **PASS** → **No issue found**. That run's plan from triage checked for error text and no failing calls, not the dropdown itself; the screenshot shows Region = E1-WB. The team lead got the "Closed after re-verification — no issue found" email.

## 2026-11-28 (later) — Write bugs confirm in strict order; support can record the reporter's answer (unblocks SUP-1064)

**Why:** SUP-1064 (write bug, `SaveStoreCluster` 404) was stuck at **Awaiting reporter**. The developer had confirmed the fix, but the report had no reporter email, so the 2-click confirmation went nowhere and Ethan offered no way forward. Owner rule: Awaiting fix → Dev confirmed → Reporter confirmed, one after another, nothing skipped.

**Changed** (spec `specs/write-bug-confirmation-order.md`)
- `POST /api/tickets/{code}/dev-confirm` (and a "Fixed" email reply on a write ticket) only while the ticket waits for a fix: `AwaitingFix`, `NeedsMoreInfo` or `Escalated`. Otherwise → 409, or the reply is ignored and logged.
- New `POST /api/tickets/{code}/reporter-confirm` (`outcome`, `recordedBy`, `note`): support records the reporter's answer. It has the same effect as the email link (`fixed` → Closed, `broken` → Escalated + Team Lead email) and is accepted only in `PendingUserConfirm`.
- No reporter email: no confirmation email is sent (it used to be "sent" to an empty list and logged). The ticket still waits for the reporter.
- Every step leaves a run in Verification runs: "Developer confirmed" and "Reporter confirmed" (via the email link, or recorded by whom, with the note).
- Ticket page Actions card follows the step:
  - waiting for a fix: dev page button;
  - waiting for the reporter: record-answer form with a confirm modal, plus a "No reporter email" warning when there is none;
  - Closed: a short summary.
- Dev page says when the reporter wasn't emailed, and why a ticket is locked.

**Verified**
- `dotnet build -o <temp>` and `npm run build`: both succeeded. API restarted on :5055.
- Wrong-state and invalid calls on SUP-1063/SUP-1064 → 409/400 with nothing changed.
- Test ticket **SUP-1065** (marked "[ETHAN TEST - please ignore]", no reporter email) walked every step in order, with each out-of-order call refused, and left 5 runs in order. It sent 2 real emails to the team lead (the test bug and the escalation).
- Ticket page checked at 1366 px light and 375 px dark (no overflow); dev page locked state checked.
- **Not done:** SUP-1064's real answer (waiting for the owner); submitting the form through the modal in the browser (tested through the API only, to avoid touching a real ticket).

## 2026-11-28 (later) — Re-run no longer trips over the error popup it is checking for (fixes SUP-1063)

**Why:** SUP-1063 ("Getting this error.", Cluster Master). The reporter's journey ended with: list call got no response (status 0), the app opened an error dialog on its own, and the reporter clicked **OK**. The replay copied that dialog and the OK click into the plan as steps to perform. On "Re-run verification" the list loaded (HTTP 200) and no error appeared, so there was no dialog and no OK button. The failed click was graded "could not follow the steps" → **Inconclusive**, and the ticket went to `Error`.

**Fixed** (spec `specs/user-journey-and-full-storage.md` AC-5)
- `JourneyAnalyzer.ReplaySteps` skips dialogs the app opened by itself and clicks inside them. A dialog counts as self-opened when the reporter took no action since arriving on the page, a call failed just before it, or its title is error-like (oops/error/failed/warning…). Dialogs opened by the reporter's own click (View, Details…) are still replayed. The popup is still caught by the plan's "no error text" check and the runner's error-UI scan.

- `PlaywrightRunnerService`: Gemini sometimes writes `".swal2-popup, text=/Oops!/i"`. Playwright cannot mix CSS and `text=` in one list, so the step threw a parse error and the run was graded **FAIL — issue reproduced** on a healthy page. Such lists are now split at top-level commas (respecting quotes, brackets and `/regex/`) and OR-ed (`Locator.Or`). A selector that still cannot be parsed marks the plan broken (Inconclusive), never a reproduction.

**Verified**
- `dotnet build -o <temp>`: succeeded.
- Offline harness against the built DLL with SUP-1063's real journey: replay = `goto /masters/business/cluster` only. Synthetic journeys: a "View" dialog and the click inside it are kept; an error popup after a failing Search, and its OK, are dropped.
- Selector harness: splitter correct on 5 lists; `Loc` in headless Chromium finds "Oops!" text and a swal popup with the mixed list, and nothing on a healthy table.
- API restarted on :5055 and SUP-1063 re-run twice. First run: FAIL on the invalid mixed selector (before the runner fix), which sent a false "Bug reproduced" email to the team lead. Second run: PASS → `NoIssueFound`, and the "Closed after re-verification — no issue found" email went to the team lead. The ticket screen shows every step green. That run's plan happened to be a plain `text=Oops!`, so the mixed-selector path was proven by the harness, not by this run.

## 2026-11-28 (later) — User journey + full web storage (fixes SUP-1060)

**Why:** SUP-1060 ("Unable to approve") ended Inconclusive. The reporter pressed Approve and `POST /api/Holiday/ApproveRejectLeave` got no response, but Ethan didn't know about the click, called it read-only and guessed a button that does not exist.

**Added** (spec `specs/user-journey-and-full-storage.md`)
- `userJourney[]` on `POST /api/hrms/issues`, stored as `SupportTickets.UserJourneyJson` (sanitised, ≤ 60 events, JWTs masked) and returned by `GET /api/tickets/{code}`.
- `Services/JourneyAnalyzer.cs`: read-only replay steps from the journey, failed-write detection, prompt formatting.
- Triage prompt gets the journey, the replay and the detected failed write. A guard turns a failed write into `WriteDestructive`. The offline plan uses the replay.
- Write-bug handler sends developers the failed write call itself and notes simultaneous status-0 calls.
- Reporter token can now come from the storage snapshot. Snapshot caps are 1 MB per value / 4 MB total, and the intake limit is 30 MB.
- Kit: journey recorder in `SupportBufferService`; the consent box is always shown; the full snapshot and the journey are sent on submit; INTEGRATION.md updated.
- Ethan UI: a "User journey" card on the ticket screen, with write clicks and failing calls highlighted.
- `docs/HRMS_JOURNEY_AND_STORAGE_PROMPT.md` (+ §5d in `HRMS_REPORT_ISSUE_PROMPT.md`) for the HRMS repo, with a target JSON journey for the SUP-1060 case, a list of failure signs and the known limits. Section 0 gives the exact `submit()` body (`authStorageSnapshot` + `userJourney` on the bug submission, including the "Still stuck?" path), and criteria 9–10 check both fields in the payload and in Ethan's intake log.

- Read-only plans with a journey are now deterministic: the journey replay runs first, then only Gemini's assertions (its clicks are dropped). Replay clicks carry a text fallback selector.

**Verified**
- `dotnet build -o <temp>`: succeeded. Offline harness against the built DLL: 17/17 (incl. replay-first merge, guessed click dropped, real `TriageAsync` → `Normalize` in mock mode). `tsc --strict` on the kit: clean. `npm run build`: passed.
- Schema applied to SupportAgentDb (`UserJourneyJson` added).
- Ticket screen at 1366 and 375 px, light and dark, with a sample journey injected in the browser: no overflow, truncation works.
- **Not run:** a real report with a journey (the HRMS change isn't applied yet, and the running API on :5055 is still the old build); re-running SUP-1060 (it would email the team).

## 2026-11-28 (later) — Support-window tickets still check the HRMS page

**Changed** (spec `specs/support-tool-issues.md` AC-1a–d)
- `TicketWorkflowService.HandleSupportToolAsync` still records the "Support window check" run. It then runs a read-only page health check (goto + no error text; the runner flags failing/empty API calls):
  - fails → triage `Bug`/`ReadOnly`, status `AwaitingFix`, "Bug reproduced" developer email (noting the stuck support window), reporter told;
  - passes → `SupportToolIssue`, explanation says the page works;
  - inconclusive → `SupportToolIssue` with a note to Re-run.
  - Re-runs email only when the outcome changes. The steps are saved in `ReproPlanJson`, so developer-reply retests work.
- Ticket detail Actions note now depends on the page check: works / could not be checked / older ticket not checked.
- `FLOW_AND_UX_PLAN.md` §4 and `API.md` updated.
- Project Master: BERGER_HRMS Base URL changed from `http://localhost:4300` (now Ethan's UI) to `http://localhost:4200` (the HRMS).
- Ethan API restarted in a Claude terminal tab (was started by Neemo).

**Verified**
- `dotnet build -o <temp>`: 0 warnings, 0 errors. `npm run build` passed.
- SUP-1055 Re-run (live Gemini, gemini-3.6-flash after 3.8 hit its daily quota): triaged SupportTool → Support window check run → page check **inconclusive** (HRMS asked for a login; no reporter session and no test login for BERGER_HRMS). Stays `SupportToolIssue`, no email.
- Ticket screen at 1366 and 375 px in light and dark: the new Actions note shows, no horizontal overflow.
- **Not run:** the pass and fail branches. That needs a page the agent can open; the mock-HRMS run was held for the owner.

## 2026-11-28 (later) — HRMS widget submit timeout (SUP-1055)

**Fixed**
- SUP-1055: a reporter's "Report a bug" stayed on "Submitting…" while the Ethan API restarted (09:24 UTC). Ethan correctly closed the follow-up report as `SupportToolIssue`, so no HRMS developer was emailed. The cause of the hang was the HRMS repo's own widget copy: unlike the kit, its `submit()` had no timeout.

**Changed**
- `D:\BERGER.HRMS\Berger.HRMS.fe.Angular\src\app\support\support-header-widget.component.ts` `submit()`: `timeout(60000)`. On timeout it shows "The support service did not answer in time, so your report was NOT sent"; on status 0 it shows "Could not reach the support service, so your report was NOT sent". A `complete` handler also clears the spinner if the request ends without an answer. The form keeps its text so the reporter can resend.

**Verified**
- `npx tsc -p tsconfig.app.json --noEmit` in the HRMS app passed (exit 0).
- Ethan API answers the HRMS origin in about 25 ms (CORS preflight 204, intake 404 for an unknown project).
- Browser test (HRMS on :4200, signed in; `fetch` patched in the page so the issue POST hung and nothing reached the API): after 60 s the component state was correct (`submitting=false`, "did not answer in time… NOT sent"). **But the screen kept spinning**: the view never redrew. A manual `ng.applyChanges` on the widget showed the error at once.
- Cause of the stuck view: the HRMS dev server (`ng serve` since 13:06) re-applies Angular hot updates (`@ng/component`) for 76 components on every page load. The hot-swapped widget keeps its old instance with a destroyed `cdr`. In this zoneless Angular 22 app, neither its `renderTick` signal nor `appRef.tick()` reaches the new view. So any async result (timeout, error, even a successful ticket) can stay on "Sending…" in this dev server. That likely explains the earlier reports where the ticket was created but the window stayed stuck. Production builds have no hot updates.
- After restarting the HRMS dev server (13:06 instance stopped; new `ng serve --port=4200` in a Claude terminal tab, up at 15:33 IST) the widget's `cdr` stayed alive. Same test, both checked on screen at 596 px:
  - hung request → at ~60 s the red alert "The support service did not answer in time, so your report was NOT sent…" appears, the button goes back to Send and the description is kept;
  - refused request (status 0) → "Could not reach the support service, so your report was NOT sent…" at once.
- No test ticket reached the database (latest is still SUP-1056). The fetch patch was removed by reloading the page.

## 2026-11-28 — Reports about the support window itself (SUP-1043)

**Fixed**
- SUP-1043 ("App not working" with a screenshot of the support window stuck on "Submitting…" during an API restart) was tested as a Territory Requisition bug and closed as No issue found. Causes: the API on :5055 ran in mock Gemini mode (empty key), so the screenshot was never read; the prompt never asked the model to read it; and Ethan had no idea a report could be about its own support window.

**Added / changed**
- Gemini key stored in user-secrets.
- `SupportToolSignals` provides:
  - the API process start time, and a "restarted N min before this report" note for reports within 10 minutes;
  - support-window wording, "stuck" wording and vague-report detection.
- Triage prompt:
  - describes the support window (Report a bug / How can I help?);
  - reads the screenshot first;
  - adds the triage type `SupportTool`;
  - adds a "Support service" line with the restart note.
  - `Normalize` clears the repro steps for SupportTool.
- Workflow: `SupportTool` gives the new terminal status `SupportToolIssue` and a "SupportCheck" run explaining why nothing was replayed. No developer email; the reporter gets an explanation (and an email when mail is on).
- Offline triage:
  - support-window wording → SupportTool;
  - "stuck" / "can't submit" only within 10 minutes of a restart;
  - a vague report with a screenshot it couldn't read → `NeedsMoreInfo` instead of No issue found.
- UI: "Support tool issue" status, "Support tool" triage badge, a "Support window check · Not replayed" run with a grey dot, an Actions note, a stepper track and a `minus` icon.
- Kit: Submit times out after 60 s with "your report was NOT sent". `HRMS_REPORT_ISSUE_PROMPT.md` §5c and acceptance criterion 10. `FLOW_AND_UX_PLAN.md` §4 and `API.md` updated.

**Verified**
- `dotnet build` passed with 0 warnings; `npm run build` passed. Kit strict compile passed, with only the existing style-budget warning.
- Offline E2E 6/6.
- Live Gemini E2E 7/7: the support-window screenshot plus "App not working" gives SupportToolIssue with no replay. The same text with an HRMS-page screenshot stays a normal page check.
- SUP-1043 re-run on a live test instance using the real screenshot folder gives SupportTool / SupportToolIssue, from the screenshot alone.
- Ticket detail and list checked at 1366 and 375 px, light and dark.

**Known issues**
- SUP-1043 keeps two extra runs from my testing: one inconclusive re-run (the test instance could not see the screenshot and the reporter session had been purged), and an earlier Support window check.
- The API on :5055 still runs the old code in mock mode until it is restarted.
- `gemini-3.8-flash` timed out after 90 s and later hit its daily quota during triage; `gemini-3.6-flash` answered.

## 2026-11-28 — BRD upload history on Modules & BRDs

**Added**
- `dbo.BrdUploads` (cascade on module delete, index `IX_BrdUploads_Module`) with a one-time idempotent backfill of the documents already on modules. Mode is taken from the vector size (256 = mock, 768 = Gemini). Applied: 2 rows.
- `BrdUploadRepository`. `ModulesController.UploadBrd` logs every attempt: Indexed (pages, OCR pages, skipped pages, chunks, embedding mode, warnings) or Failed (with the reason the user saw). If writing the log fails, the upload still succeeds and a warning is logged.
- `GET /api/projects/{projectId}/brd-uploads?moduleId=` returns the list newest first, with `isCurrent` set on the latest indexed upload per module. Unknown project → 404.
- UI: an "Upload history" card under the modules. It has a module filter, size, error and warning lines, a Mock/Gemini pill, Current/Replaced/Failed status, and a relative time with the full date on hover. It reloads after an upload or a delete, and rows stack below 720 px.

**Verified**
- `npm run build` passed. `dotnet build -o <temp>` passed.
- Test API on :5058 against SupportAgentDb, with a temporary project: 5 uploads (v1 and v2 of one module, a `.csv`, an empty `.txt`, another module's BRD). 10/10 checks passed: all 5 were logged newest first, v2 is Current and v1 Replaced, both failures kept their reason, the filter returns 2 rows, and an unknown project gets 404. The project was deleted afterwards, and only the 2 backfilled rows remain.
- Browser check at 1366 and 375 px, light and dark: no horizontal overflow. Fixed one stray leading space in the Pages cell.

**Known issues**
- The API on :5055 has to be restarted to serve the new endpoint. Until then the card shows a load error.

## 2026-11-28 — Report names the right screen; evidence rules (SUP-1023)

**Fixed**
- A vague "app not working" report from Territory Requisition was triaged as a dashboard bug. The HRMS router still said `/dashboard`, and an empty dashboard widget list was counted as the failure.

**Added / changed**
- `GET /api/hrms/modules` and a module picker in the kit. The kit also gets `routeProvider`, a `pageHintHeader` (`Menu_url`) fallback for generic routes, and `contextProvider` (screen title, breadcrumb, open dialogs with `component`, `openedFrom`, `openedBy`).
- `SupportTickets.PageContextJson` stores the context, sanitised at intake. Ticket detail shows a "Reported inside" row.
- Triage prompt:
  - a vague report gets only a page health check;
  - a dialog report opens the dialog by clicking the recorded control and checks inside it, never pressing Save, Submit or Delete.
- Runner:
  - an empty list counts as a failure only for missing-data reports, otherwise it is a note;
  - write-like clicks are skipped;
  - when a click or fill fails and there is no other evidence, the run is inconclusive;
  - a note flags a mismatch between the report host and Project Master.
- Docs: `HRMS_REPORT_ISSUE_PROMPT.md` §5b, new `HRMS_MODAL_CONTEXT_PROMPT.md`, `INTEGRATION.md` table.

**Verified**
- E2E against a mock HRMS with a temporary project. Offline suite passed. Live Gemini suite 13/13: the vague report plus an empty list gives No issue found; missing data and a 500 error are reproduced; the dialog plan clicks "+ Add New" and finds the empty dropdown; Save was never pressed. The kit compiles under a strict ngc check.

**Known issues**
- `gemini-3.8-flash` returned 503 and a 90 s timeout during triage. The fallback `gemini-3.6-flash` answered.
- The HRMS still has to adopt the updated kit and send `pageContext`.

## 2026-11-28 — Secrets out of appsettings.json (GitHub-ready)

**Changed**
- `Ethan.Api.csproj`: added `<UserSecretsId>`. `Program.cs`: loads user-secrets in every environment, then re-adds environment variables and command-line args so they keep priority. `dotnet run` starts in Production here because there is no `launchSettings.json`.
- Moved `Gemini:ApiKey`, `Mail:AgentEmail`, `Mail:AppPassword` and `App:HmacSecret` into the user-secrets store, copied by a script without printing them. They are blank in `appsettings.json`.
- README §2: documents the four `dotnet user-secrets set` commands and what falls back when a value is missing.

**Verified**
- `dotnet build backend/Ethan.Api -o <temp>`: 0 warnings, 0 errors. The build contains the UserSecretsId.
- Stored values compared with the old ones: all 4 match. A Production-environment config probe reports all 4 set, and `App__HmacSecret` in the environment overrides the stored value.
- Full-repo scan (including PDFs/DOCX, excluding gitignored folders) finds no secret value.

**Known issues**
- The running API on :5055 was not restarted. It keeps its loaded config until the next restart.
- The Gemini key and Gmail app password appeared in a Claude Code session's tool output: rotate them. `App:HmacSecret` was still the template placeholder: replace it with a random value. Links already sent will stop verifying.

## 2026-11-28 — Designed BRD and PRD (PDF)

**Built**
- `docs/Ethan-BRD.pdf` (12 pages): executive summary with pilot snapshot, business context, objectives + KPIs, scope, RACI, swimlane process, BR-01–BR-16, business rules, risks heat map, value model, roadmap, sign-off.
- `docs/Ethan-PRD.pdf` (19 pages): vision, personas, journeys, F1–F9 with acceptance criteria, state machine, AI/RAG design, architecture, API, ER diagram, Sushi design system, real product screens, NFRs, engineering approach, BR→F traceability.
- Sources in `docs/print/` (HTML + `ethan-print.css` with Sushi tokens + `print.js`); rebuild with `bash docs/print/build.sh` (headless Chrome, no new packages).
- Screenshots in `docs/print/img/` taken from the running UI and cropped so no reporter token, captured cURL or personal email appears.

**Verified**
- Both documents rendered; the build script reports no overflowing page. Every page checked as an image; PDFs opened in the browser viewer (cover, TOC page numbers, diagrams render).
- Pilot figures (17 tickets, 16/16 read-only bugs with a run, 20 runs, 50 questions / 26 answered, 55 chunks) read from SupportAgentDb via ethan-sql on 2026-11-28; endpoint count (27) from the controllers.

**Known issues**
- Value model figures are illustrative placeholders (labelled as such). Approver names on the BRD sign-off page are blank.

## 2026-11-28 — Help assistant: full answers, no cut-off passages

**Fixed**
- Answers in the HRMS help window stopped mid-sentence ("For Existing Manpower: the associate's name or…"). Cause: the Territory Requisition SOP had been embedded with mock vectors (Gemini embedding failed at upload), which forced offline passage mode, and that mode cut the passage at 700 characters.
- `KnowledgeService`: offline passage mode only when Gemini itself is off (`MockGemini`/no key). Mock-embedded chunks are searched lexically and the live model still writes the answer.
- Passage fallbacks (offline, or the model failing) now show the whole section, rebuilt from its consecutive chunks with the overlap removed; sections over 4,000 characters stop at a line/sentence end and point to the section and pages.
- Verified on port 5058 against `BERGER_HRMS`: live answer with 3 steps; offline shows the complete "Prerequisites" section (1,085 chars), no ellipsis.
- Help assistant speed: chat answers no longer wait 10 s to retry a busy model (429/503); they hand over to the next model at once, try lite models first (heavy triage model last), and give each model at most 10 s. Measured on a test instance: normal 1.4–1.6 s; with the first model failing 1.4–1.9 s (was 10.9–25 s). Triage keeps its retry-then-fallback behaviour.
- The slow answer reported at 12:13 IST came in while Neemo was restarting the API (answer logged 14 s after the process started), not from the assistant itself.
## 2026-11-28 — Ethan identity, Sushi UI, AI-driven setup

**Built**
- Product renamed to **Ethan** in the UI, page titles, Swagger ("Ethan API"), email sender name, reporter confirmation page, API log line.
- Logo: speech bubble + "E" made of three triage lanes + AI spark (`public/ethan-logo.svg`, `favicon.ico`, `ethan-logo-48.png`, `docs/brand/`).
- Sushi design system (`src/styles.scss`): Sushi colour ramps, semantic tokens, light + dark, red gradient primary, tonal button, teal focus ring, DM Sans.
- Theme toggle in the top bar (`core/theme.service.ts`), no-flash inline script in `index.html`.
- Neemo-style shell: sidebar on the window colour, content in a rounded panel; only the panel scrolls; scroll resets on navigation.
- Claude Code setup: `CLAUDE.md`, 5 rules, 3 hooks, 4 skills, 3 subagents, `ethan-sql` MCP server (6 read-only tools).
- Docs: `docs/sdd/*`, `docs/add/*`, `docs/DESIGN.md`, `docs/CLAUDE-CODE-SETUP.md`, new README.

**UI glitches fixed (found in the browser)**
- Projects table scrolled sideways at 1366px: long Base URL now truncates (`td.fill` + `.cell-url`), names/teams no longer wrap mid-cell.
- Tickets table cut off the "Updated" column: issue column flexes and truncates; reporter email truncates with a tooltip.
- Teams: the "Projects" footer floated mid-card in shorter cards; cards are now flex columns.
- Ticket detail: sticky right rail taller than the screen hid the Actions card; now scrolls normally.
- Dev-verify page: header row was centred with extra padding (component `.wrap` class collided with the global `wrap` helper); renamed `.page-wrap`.
- "Drop a BRD / PRD here**or** click" and repro steps lost their spaces (Angular strips whitespace between elements).
- Missing `.block` helper made guide hints run inline.
- Mobile: hidden sidebar cast a shadow on the left edge; breadcrumb showed an orphan chevron; Escape now closes the menu; odd stat tile spans the row.
- Every native scrollbar replaced by one slim themed style (Chromium + Firefox); tabs scroll without a bar.
- Drawers/modals: `visibility` transitions so hidden overlays are not focusable; footers hide when empty.

**Cleaned up**
- Removed the old root `SupportAgent.Api/` (flat, superseded by `backend/`) and `database/schema_and_seed.sql` (Recycle Bin).
- `demo-assets/` → `docs/samples/`. Old Angular boilerplate favicon replaced.

**Verified**
- `npm run build` (frontend) passed. API compiled with `dotnet build -o <temp>` (0 warnings, 0 errors).
- Browser at 1366×820 and 375×812, light and dark: Projects, Teams, Modules, Tickets, Ticket detail, Integration, Dev-verify, New project drawer, mobile menu. No console errors; no page-level horizontal overflow.
- MCP smoke test: tools listed; info, stats, ticket, describe work; UPDATE and `TestPassword` refused; JWTs masked.
- Hook tests: 11/11 cases; all 43 current source/config files pass `validate-edited`.

**Known issues / not done**
- Folders and C# namespace still named `SupportAgent` (servers were running). Build output folders not deleted for the same reason.
- `appsettings.json` still holds real secrets; move them to user-secrets and rotate.
- HTML emails keep the old slate palette.
- No automated tests exist.

## 2026-11-28 (later) — Folder and namespace rename

- `backend/SupportAgent.Api` → `backend/Ethan.Api` (`Ethan.Api.csproj`, C# namespace `Ethan.Api`, output `Ethan.Api.dll`).
- `frontend/support-agent-ui` → `frontend/ethan-ui` (npm package and Angular project `ethan-ui`, build output `dist/ethan-ui`; lockfile synced with `npm install --package-lock-only`).
- `window.ETHAN_API_URL` is the preferred UI override; `window.SUPPORT_AGENT_API_URL` still works.
- Kept on purpose: database `SupportAgentDb`, `SetApplicationName("SupportAgent")`, protector `SupportAgent.ReporterToken.v1`, the HRMS kit's `SUPPORT_AGENT_API_URL` constant.
- Build output deleted and regenerated. `.claude/launch.json` now has `ethan-api` (5055) and `ethan-ui` (4200).
- Paths updated in CLAUDE.md, README, rules, skills, agents and docs.
- Leftover processes from an idle E2E session (API on 5057, mock HRMS on 4310, Playwright driver, its shell) were stopped with the owner's approval to release the folder.

**Verified:** `dotnet build backend/Ethan.Api` (0 warnings, 0 errors); `ng build` → `dist/ethan-ui`; API running from `backend\Ethan.Api` (Swagger title "Ethan API", 18 paths); UI on 4200 loads Projects, Tickets and ticket detail with live data and screenshots; logo, favicon and PNG return 200.

## 2026-11-28 (later) — BRD reader ported from D:\Reader

**Built** (spec `docs/sdd/specs/brd-reader.md`)
- `backend/Ethan.Api/Services/Brd/`: `TextNormalizer`, `TextBoundaries` (from Reader), `BrdChunker` (Reader's window + one section per chunk + page spans), `PdfBrdReader` (words → lines → paragraphs, headings from size/bold/numbering, table rows as "a | b", running headers/footers removed), `TextQualityAnalyzer` (scanned, unmapped glyphs, legacy Indic fonts, visual order), `DocxBrdReader` (heading styles/outline levels, table rows "Header: value · …", honest page breaks, text boxes once), `PlainTextBrdReader` (strict UTF-8 / UTF-16 BOM, `\f` pages, Markdown headings), `BrdFileType` (magic bytes), `BrdDocumentReader` (orchestrator + OCR batching).
- `GeminiClientService.OcrPdfPagesAsync` (5th AI touchpoint); options `OcrModel`, `OcrPagesPerRequest` (4), `MaxOcrPagesPerUpload` (40), `OcrMaxBatchBytes` (15 MB).
- `RagDocumentService` rewired; retrieval gives triage `[Section · p. N]` + text.
- Schema (applied): `ModuleDocChunks.StartPage/EndPage`, `ProjectModules.BrdPageCount/BrdOcrPages`. API: upload result adds `pageCount, ocrPages, skippedPages, warnings`; chunks add `startPage, endPage`.
- UI: Modules card shows pages / OCR pills; chunk drawer shows "p. N"; upload toast shows pages + OCR; warnings toast.
- Samples: `docs/samples/sample-hrms-leave-brd.pdf` and `.docx` (generated: headings, rule table, running header/footer).

**Verified**
- `dotnet build` 0 warnings / 0 errors; `ng build` passed.
- Offline harness 26/26: generated PDF/DOCX, Ethan's Markdown sample, Reader's English PDF, scanned Bengali PDF (skipped with warning in mock mode), Bengali DOCX (grapheme-safe, NFC), rejections (renamed PDF, .doc as .docx, ANSI .txt, .exe), chunk overlap and sentence ends.
- Live API on a temporary module (deleted afterwards): DOCX → 2 pages / 3 chunks, PDF → 3 pages / 5 chunks, scanned PDF → 1 OCR page via gemini-3.5-flash-lite in 2.3 s with correct Bengali text, fake PDF → 400. Rows checked with the `ethan-sql` MCP server.
- Browser: Modules card + chunk drawer at 1366 and 375 px, dark and light; no overflow.

**Not verified**
- The OCR pill in the UI was only checked through the stored value (`BrdOcrPages = 1`), not seen on screen.
- A multi-batch OCR (more than 4 scanned pages) and the 40-page cap were not run live (they would spend quota).
- Triage quality with the new citations was not re-run on existing tickets.

## 2026-11-28 (later) — Browser check of the BRD upload flow + heading fix

**Checked in the browser** (pane visible): Modules → Add module drawer → temporary module `BRD upload check (temporary)` → dropped a real BRD from another project (`D:\VibeCodingLMS\docs\BRD.pdf`, 435 KB, 6 pages) into the dropzone → spinner → toast "16 chunks indexed · BRD.pdf · 6 pages · Gemini embeddings" in 3.1 s → card shows chunks + pages → View chunks shows section and page per chunk.

**Fixed (found by that real document):**
- Table header rows (`STATUS | DATE | OWNER`, `AREA | INCLUDED`) were taken as headings because the ALL-CAPS rule ran before the table check. Table-like lines are now never headings (`PdfBrdReader.IsHeadingLine`, `HeadingDetector`).
- Wrapped fragments of large text ("to", "author)") became headings. A heading may no longer start with a lowercase letter.
- Result: 19 → 16 chunks; real sections In scope, Out of scope, Open questions for the owner now appear. Offline harness still 26/26.

**Known, not fixed:** words of a large multi-line cover title can come out of order when their baselines differ slightly ("One place teach, to learn").

## 2026-11-28 (later) — Help assistant in the HRMS support window

**Built** (spec `docs/sdd/specs/process-guide.md`)
- API `POST /api/hrms/knowledge/ask` (`KnowledgeController`, `KnowledgeService`, `KnowledgeRepository`): project-wide retrieval over BRD chunks (current page's module boosted), score gate, grounded JSON answer (`GeminiClientService.AnswerFromDocumentsAsync`, 6th AI touchpoint) with steps + sources, out-of-knowledge / no-documents messages, follow-ups (last 6 turns), mock-mode extractive answer, 20/min per-IP rate limit, `KnowledgeQueries` log (table applied). Options section `Knowledge`.
- Gemini: a 429 for a used-up daily quota now parks that model for 15 min (all calls); answers start with flash-lite and have a 25 s budget.
- Kit widget (`hrms-integration-kit/support-header-widget.component.ts`): "Help" button; window opens on the assistant (suggestions, chat, steps, sources, typing indicator, errors); **Report a bug** header button opens the unchanged bug reporter with **← Back to help**; "Still stuck? Report a bug" pre-fills the description. Inputs `showAsk`, `defaultTab`. `INTEGRATION.md` updated.
- Ethan UI: HRMS API & Kit lists the assistant endpoint. (A chat tester was built, then removed at the owner's request: no assistant inside Ethan.)
- `docs/HRMS_PROCESS_GUIDE_PROMPT.md`: ready-to-paste prompt for the HRMS app's own (customised) widget.

**Verified**
- `dotnet build` 0 errors; `ng build` passed; kit widget passes `ngc` with strict templates.
- API: in-scope answer with source, follow-up in context, weather / coding / prompt-injection → out of knowledge, project without BRDs → no documents, 404, 400, 429 after the limit. Answer times 0.5–2.4 s after the model-order fix (were 15–20 s).
- Browser (before the owner's change): the tester chat answered and showed the out-of-knowledge reply; found and fixed Enter being ignored after fast typing and a project dropdown showing the wrong project. After the change: HRMS API & Kit page shows both endpoints, no assistant, no overflow at 1366 / 375 px.

**Not verified**
- The widget running inside the HRMS app (that happens when the HRMS prompt is applied).
- Answers about Territory Requisition: no Territory Requisition BRD is uploaded in Ethan yet, and the HRMS's project `BERGER_HRMS` has no modules.



