# Spec: Answer narration (ElevenLabs voice + step images)

**Status:** Done · **Owner:** shankha1997 · **Date:** 2026-12-22

## 1. Problem
Grounded answers are long step lists with screenshots. Users want to *listen* to an answer and watch the matching screenshot for each step, like a short walkthrough video, instead of reading and scrolling.

## 2. Users & scenarios
- As an admin testing a project in the Playground (or replaying one from History), I want to press Listen on an answer and hear it read aloud while the screenshot of the step being spoken is shown, so I can follow the procedure hands-free.

## 3. Acceptance criteria
- **AC-1** Given `ELEVENLABS_API_KEY` is set, a completed, in-scope assistant answer with a saved `messageId` shows a "Listen" button (Playground and History). Without the key the button is hidden.
- **AC-2** Pressing Listen requests `POST /api/chat/narration` with `{ sessionId, messageId }`; while it loads the player shows "Generating voice…".
- **AC-3** The narration script is the answer text followed by "Step N. …" for each step, with markdown, `[Tag]` prefixes and citation marks removed. It is capped at 5,000 characters (cut at a sentence end).
- **AC-4** The response carries the MP3 audio and one segment per spoken part (`intro`, then each step) with start/end seconds taken from ElevenLabs character timestamps and the image ids of that step (`stepNumber`). Images without a step belong to the intro.
- **AC-5** While playing, the player shows the image of the current segment (keeping the last image when a segment has none), the segment text as a subtitle, a seek bar with one marker per segment, and play/pause. Clicking a marker jumps to that segment.
- **AC-6** Narrating the same message again within the API process lifetime reuses the cached audio (no second ElevenLabs call).
- **AC-7** Errors: unknown session/message → 404; out-of-scope or user message, or empty script → 400; key not configured → 503; ElevenLabs failure → 502 with its status. The UI shows a toast.
- **AC-8** (2026-12-22) AI Settings has an "ElevenLabs Voice" card: masked stored key (last 4), source (Settings or .env), validated time, a key input with show/hide, Save & Validate / Test Connection and Clear Key. A key saved here is encrypted (DPAPI, own protector purpose) in `ai_provider_settings` (row `provider = ElevenLabs`) and wins over `ELEVENLABS_API_KEY`; clearing it falls back to .env. Validation is a 2-character text-to-speech call (works with a key restricted to Text to Speech). Listen appears/disappears without an API restart.

## 4. Ticket lifecycle impact
None.

## 5. API contract changes
- `POST /api/chat/narration` (new) — see `docs/sdd/API.md`.
- `GET /api/dashboard/...` AI status gains `voiceEnabled` (added field).

## 6. Data changes
No schema change. AC-8 adds one row (`provider = ElevenLabs`) to the existing `ai_provider_settings` table. Audio is cached in memory only.

## 7. UI
Shared `app-chat-message-card` (Playground + History): ghost "Listen" button next to Copy. Player (`app-answer-player`) opens inside the answer: 16:9 stage with cross-fading image, subtitle, play/pause, seek bar with segment markers, close. Loading skeleton, error toast, no-image answers show the subtitle card only. Nebula tokens; light + dark; 375px and 1366px.

## 8. Emails & AI
New external AI touchpoint: ElevenLabs text-to-speech (`POST /v1/text-to-speech/{voice_id}/with-timestamps`, model `eleven_flash_v2_5` by default). Only stored answer text is sent, on explicit user action. Approved by owner 2026-12-22.

## 9. Security & safety
`ELEVENLABS_API_KEY` lives in `.env` / user-secrets, or encrypted in `ai_provider_settings.api_key_enc` when saved from Settings; only the last 4 characters reach the browser, never logged. The endpoint narrates stored messages only (no free text), so it cannot be used to spend credits on arbitrary text; the existing per-minute rate limit is not applied (UI-only route like the rest of `/api/chat-history`).

## 10. Out of scope
Public `/api/v1` chat and the embed widget; voice picker UI; video file export; narrating while streaming; persisting audio to Storage.

## 11. Open questions / assumptions
- **Assumption:** `eleven_flash_v2_5` returns `alignment` on `/with-timestamps` (docs do not list per-model support). Falls back to an even split of the duration by characters when `alignment` is null.

## 12. Verification plan
xUnit: script building, timestamp → segments, cap, not-configured. Vitest: player picks the segment for a time. Browser: Listen button and player in light/dark at 1366/375; a live spoken answer once the owner sets the key.
