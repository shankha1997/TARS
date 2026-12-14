# Spec: Chat answer reliability and speed

**Status:** Done · **Owner:** product owner · **Date:** 2026-12-14

## 1. Problem
Questions covered by the uploaded documents were refused or answered with a raw excerpt, after 14–17 s:
- No thinking level was sent, so `gemini-3.8-flash` used its medium default and often passed the 14 s first-output limit.
- With a live key on 2026-12-14, `gemini-3.8-flash` and `gemini-3.6-flash` sent nothing within 14 s or answered 503 even with low thinking; each question waited for them again.
- When every model answered 429/503, the excerpt fallback was returned at once, with most of the 60 s budget unused.
- The prompt refused unless the excerpts "clearly answer" the question, against `knowledge-accuracy.md` AC-9.
- After a topic change, the previous question was still searched with the new one.

## 2. Users & scenarios
- As a Playground or API user, I want documented questions answered quickly and the same way each time.

## 3. Acceptance criteria
- **AC-1** Answer requests to Gemini 3+ models send `thinkingConfig.thinkingLevel = LOW`, except flash-lite (lower default); older models get no `thinkingConfig` (they answer 400).
- **AC-2** When the last model fails with 429/5xx, a timeout or an answer cut off mid-stream, and at least one model is not parked, the usable models are tried again after 2 s, at most four times within the 60 s budget. Then the excerpt fallback applies.
- **AC-2a** A streamed answer must start within 8 s. A model that times out is parked for 5 minutes, so retries and the next questions skip it.
- **AC-2b** An error Gemini sends inside a started stream (seen live: 503 high demand) counts as busy and is logged with its message.
- **AC-3** A partly covered question gets the documented part plus what is missing. A question no excerpt is about is still refused.
- **AC-4** In a single-container project, a self-contained question about other documents is searched alone; "can you please elaborate?" still uses the previous question.

- **AC-5** A process split into one SOP per role (up to 8 documents) contributes the steps of every document; up to 30 excerpts and 40 answer steps.

## 4. Ticket lifecycle impact
None.

## 5. API contract changes
None.

## 6. Data changes
None. `schema.sql` only finds the retired `Teams` foreign keys by lookup instead of by name.

## 7. UI
None.

## 8. Emails & AI
No emails, no new AI touchpoint (touchpoint 6 prompt and parameters).

## 9. Verification plan
`dotnet test`; with a valid key, ask both reported questions several times and compare time, model and answer.

**Result 2026-12-14** (live key, keyword search because no Qdrant URL is set; every answer came from `gemini-3.5-flash-lite`):
| | Before parking | After |
|---|---|---|
| Territory requisition, first question | 48.9 s | 12.5 s, 12.7 s |
| Territory requisition, stalled model parked | n/a | 3.4–5.9 s (5 runs) |
| "can you please elaborate?" | n/a | 3.6 s, 3.9 s; one raw excerpt after 13.5 s before the second retry was added |
| Department transfer, documents not uploaded | 5.0 s, refused | 1.5 s, 1.7 s, refused |
| Department transfer, its 7 SOPs uploaded | n/a | Answered 8 of 8 with AC-5: 4.2–4.8 s; 8.6 s with one 503 mid-answer; 13.8 s when a stalled model is met first |
