# Spec: Help assistant — streamed answers

**Status:** Done · **Owner:** TARS team · **Date:** 2026-11-30

## 1. Problem
The HRMS support window asks a question with one blocking `POST /api/hrms/knowledge/ask`. The API retrieves excerpts, waits for
Gemini's **whole** JSON answer, and only then replies; the user stares at three dots for 3–25 s and then the full answer, steps and
sources pop in at once. Chat should feel live: the answer should appear while it is written.

## 2. Users & scenarios
- As an HRMS user, I want to see the answer appear word by word and the steps one by one, so I know TARS is working and can start reading at once.
- As an HRMS integrator, I want existing installs that still call `/ask` to keep working unchanged.

## 3. Acceptance criteria
- **AC-1** Given a how-to question with matching documents, when the user asks it in the support window, then a status line
  ("Searching the documents…", then "Writing the answer…") replaces the three dots, the answer sentence grows as Gemini writes it,
  each step appears as soon as it is complete, and sources + "Still stuck? Report a bug" appear when the answer is done.
- **AC-2** The final message (text, steps, sources, attachments, candidates, reason, intent) is identical to what `/ask` returns for
  the same question; the final `done` event carries the full `KnowledgeAnswerDto` and the client renders from it.
- **AC-3** Replies that the server writes itself (out of knowledge, no documents, can't-act-in-HRMS, document hand-out, which-document
  question, offline/mock passage) are never streamed as model text: the model's partial text is shown only once the model has said the
  intent is `how_to`, `information` or `clarify` **and** `inScope: true`, and the server has not overridden the intent (explicit
  document request, action request/status rules). Otherwise the client sees status events and then `done`.
- **AC-4** If the model fails or times out after text was streamed, the server sends `reset` and the client clears the partial
  text; the next fallback model streams, or the best-passage fallback arrives in `done`. The user never sees two answers mixed.
- **AC-5** `POST /api/hrms/knowledge/ask` is unchanged (same body, same response, same status codes).
- **AC-6** Validation and lookup errors on the stream endpoint return normal JSON errors (400 / 404 / 409 / 429) before the stream
  starts; the kit shows the same messages it shows today. An error after the stream started is an `error` event with a message.
- **AC-7** Against an older TARS without the stream endpoint (404 with no JSON `error`), the kit falls back to `/ask` once and works as today.
- **AC-8** Every streamed question is logged once in `KnowledgeQueries`, exactly as `/ask` logs it (one row, same columns).
- **AC-9** Closing the window or leaving the page aborts the stream; the API stops the Gemini call (request cancellation).
- **AC-10** The stream is not buffered by the server (first event within ~1 s of the request; `Cache-Control: no-cache`,
  `X-Accel-Buffering: no`).

## 4. Ticket lifecycle impact
None.

## 5. API contract changes
New row in `docs/sdd/API.md`:

`POST /api/hrms/knowledge/ask/stream` — same request body as `/ask`. Response `200 text/event-stream`, events (each `data:` is JSON):
| event | data | when |
|---|---|---|
| `status` | `{ phase: "searching" \| "writing" }` | retrieval started / model call started |
| `delta` | `{ text }` | more answer text (append) |
| `step` | `{ index, text }` | one complete step (0-based) |
| `reset` | `{}` | discard partial text and steps (model fell back) |
| `done` | `KnowledgeAnswerDto` (same shape as `/ask`) | final answer; stream ends |
| `error` | `{ error }` | failure after the stream started; stream ends |

Errors before the stream: 400 validation · 404 unknown projectCode · 409 project inactive · 429 rate limit (shares the `/ask` 20/min per IP limit).

## 6. Data changes
None (logging reuses `KnowledgeQueries`).

## 7. UI
HRMS integration kit `support-header-widget.component.ts` only (the TARS SPA does not host the assistant):
- `fetch` + `ReadableStream` SSE reader (no new dependency; native `fetch` also keeps the HRMS's own HTTP interceptors and the
  support capture out of it, as `SKIP_SUPPORT_CAPTURE` does today).
- The bot bubble is created on the first status event and filled progressively; three dots stay until the first text arrives,
  with the status line under them.
- Composer stays disabled while answering (as today). Errors, retry and "Try again" behave as today.
- TARS SPA: the Integration page lists the stream endpoint next to the help-assistant endpoint.

## 8. Emails & AI
No emails. No new AI touchpoint: touchpoint 6 (help-assistant answers) switches from `generateContent` to
`streamGenerateContent?alt=sse` for the stream endpoint only; same prompt, same models, same fallback order, same JSON output.

## 9. Security & safety
- Same CORS policy, same rate limit, same 64 KB request limit as `/ask`.
- Partial model text is gated as in AC-3, so a prompt-injected question cannot get unchecked model text shown before the server's
  intent rules run.
- No secrets in events or logs. Document links still only in `done` (signed, 15 min).

## 10. Out of scope
- A "Stop generating" button; streaming in the TARS SPA; WebSockets/SignalR.

## 11. Open questions / assumptions
- **Assumption:** The HRMS in the screenshot uses a customised copy of the kit widget; the HRMS team copies the updated kit file (or merges the `sendQuestion` change) into their app.
- **Assumption:** Overall answer budget stays `Knowledge:AnswerTimeoutSeconds` (25 s); the 10 s per-model limit applies to the first streamed text, not the whole answer.

## 12. Verification plan
- `dotnet build`, `dotnet test` (new unit tests for the partial-JSON answer extractor).
- `curl -N -X POST .../ask/stream` → events arrive incrementally; `done` matches `/ask` for the same question.
- Kit: build the HRMS sample/host and ask a how-to, an out-of-scope, a document and an action question; watch text grow; close mid-answer.
- `tars_sql_query` on `KnowledgeQueries`: one row per streamed question.
