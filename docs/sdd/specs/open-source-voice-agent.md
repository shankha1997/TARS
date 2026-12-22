# Spec: Open-source, bring-your-own-keys voice agent

**Status:** Done, except the live install into an empty Supabase project (not run) · **Owner:** shankha1997 · **Date:** 2026-12-22

## 1. Problem
TARS runs on the owner's keys from `.env` and hands out three routes per project. It should be a tool anyone can clone: paste your own Supabase, Gemini and ElevenLabs keys, have them checked, and get **one** streaming endpoint to drop into your own project, which can also explain the answer out loud.

## 2. Users & scenarios
- As a developer who cloned TARS, I paste my three keys in the browser and see which ones work, without editing files.
- As that developer, I call one endpoint from my own app and receive the answer as text and, if I ask, as speech.

## 3. Acceptance criteria
- **AC-1** The only callable public endpoint is `POST /api/v1/projects/{code}/chat/stream`. `POST …/chat` and `GET …/health` are gone (404) and Swagger lists only the streaming endpoint. The signed image/document links that appear *inside* a streamed answer still open.
- **AC-2** With `voice: true` and a grounded answer, the stream sends `done` and then one `audio` event (MP3 + step timings). If speech fails it sends `audio_error {error}`; the text answer is unaffected. Without `voice`, the stream is exactly as before.
- **AC-3** `/setup` has one station each for Supabase, Gemini and ElevenLabs. Each checks the key against the provider before saving and shows the provider's message. A key that fails never replaces a working one.
- **AC-4** Supabase needs the project URL, the secret key and the Postgres connection string (`postgresql://…` or `Host=…`). Publishable/anon keys are refused with an explanation.
- **AC-5** Connecting an empty Supabase project installs the TARS schema. If only some TARS table names exist, nothing is changed and the user is told to use another project.
- **AC-6** The connection takes effect without an API restart, survives restarts, wins over `.env`, and can be removed (falls back to `.env`).
- **AC-7** With no Supabase connection the API starts, studio routes answer 503 with a clear message, and the UI opens `/setup`.
- **AC-8** Studio (management) routes and the keyless Playground header work only from the machine running TARS, unless `App:AllowRemoteStudio` is true.
- **AC-9** UI: claymorphism in light and dark, animated 3D illustrations, still under `prefers-reduced-motion`.

## 4. Ticket lifecycle impact
None.

## 5. API contract changes
See `docs/sdd/API.md`: `/chat` and `/health` removed, `voice` + `audio`/`audio_error` added, `/api/settings/supabase` added.

## 6. Data changes
No table changes. `001_schema.sql` revokes `anon`/`authenticated` rights on TARS tables only; it used to revoke them on every table in `public`, which would break another app sharing the Supabase project.

## 7. UI
New `/setup`. Every screen restyled through tokens. The Projects drawer shows the one endpoint with cURL, JavaScript (text + voice) and C# snippets. The Playground has a Voice toggle. The Gemini-only onboarding banner/modal is replaced by `/setup`.

## 8. Emails & AI
No new provider. ElevenLabs is now also called from the public endpoint, only when the caller sends `voice: true`.

## 9. Security & safety
- The Supabase connection is encrypted with Data Protection in `backend/Tars.Api/keys/supabase.connection` (gitignored). The browser only ever gets the URL, host and last 4 characters.
- AC-8 exists because these routes have no login and can reveal keys, while the streaming endpoint is meant to be reachable by other apps. A request carrying a forwarding header (reverse proxy, tunnel) counts as remote.
- Voice spends the instance owner's ElevenLabs credits; it needs a valid project key and shares the chat rate limit.

## 10. Out of scope
Hosted multi-tenant service, user accounts, choosing a voice in the UI, streaming audio sentence by sentence, a licence file (owner's choice).

## 11. Open questions / assumptions
- **Assumption:** self-hosted: each person runs their own TARS. One instance has one set of keys.
- **Assumption:** the Supabase API key alone is not enough: it cannot create tables or run vector SQL, so the connection string is asked for too.

## 12. Verification plan
xUnit: connection-string parsing, key-type checks, store round trip, runtime swap, access guard, stream events. Browser: `/setup` and every page, light + dark, 1366 px and 375 px. Live: a streamed answer with `voice: true`; removed routes return 404.
