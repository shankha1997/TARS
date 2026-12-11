# Prompt for the HRMS app: stream the help assistant's answers

Paste everything below the line into Claude Code (or another coding agent) opened in the **HRMS Angular repository**.
TARS side is done (spec `docs/sdd/specs/assistant-streaming.md`); the reference implementation is
`hrms-integration-kit/support-header-widget.component.ts` (`streamQuestion`, `onStreamEvent`, `liveTurn`, `endStream`).

---

## Task: make the HRMS Assistant chat stream TARS's answers

Our HRMS has an "HRMS ASSISTANT" support window (left panel with the robot, right panel "How can I help?", an answer card with
numbered steps, "From: <document> · <section>, p. N" source chips, a copy button and "Still stuck? Report a bug"). Today it asks
TARS with one blocking call and shows nothing but a typing indicator until the whole answer arrives:

```
POST {TARS_API_URL}/api/hrms/knowledge/ask      body: AskBody      → 200 KnowledgeReply (JSON)
```

TARS now also offers a **streaming** version of the same call. Switch the chat to it so the answer appears while it is written.
Find the component that makes the `/api/hrms/knowledge/ask` call first (search for `knowledge/ask`), read how it renders the
messages, then change it. Do not redesign the window: keep every existing look, state and button.

### The endpoint

```
POST {TARS_API_URL}/api/hrms/knowledge/ask/stream
Content-Type: application/json
Accept: text/event-stream
Body: exactly the same AskBody as /ask (projectCode, question, history[], moduleName, routePath, pageUrl, reporterEmail, reporterRole)
```

- **Errors before the stream** are normal JSON with an `error` field: 400 validation, 404 unknown project, 409 project inactive,
  429 rate limit (shared with `/ask`, 20 questions/min per IP). Show them exactly as the current code shows `/ask` errors.
- **404 with no JSON `error`** means the TARS server is older and has no stream endpoint: fall back to the existing `/ask` call
  (and keep using `/ask` until the page reloads).
- **200** = `text/event-stream`. Each event is `event: <name>\ndata: <json>\n\n`:

| event | data | what the UI does |
|---|---|---|
| `status` | `{ "phase": "searching" \| "writing" }` | Keep the typing indicator and show "Searching the documents…" / "Writing the answer…" next to it |
| `delta` | `{ "text": "…" }` | Append to the answer text. On the first `delta`/`step`, replace the typing indicator with the assistant bubble |
| `step` | `{ "index": 0, "text": "…" }` | Append one numbered step (it is complete; render it immediately) |
| `reset` | `{}` | Remove the half-written bubble (text and steps) and show the typing indicator again; more events follow |
| `done` | the full `KnowledgeReply`, identical to what `/ask` returns | Replace the live bubble with the normal final message rendered from this object (answer, steps, sources, attachments, candidates, tags, "Still stuck?"). Stream ends |
| `error` | `{ "error": "message" }` | Remove the live bubble, show the failure message with the existing "Try again". Stream ends |

TARS only streams text for real answers. Out-of-knowledge, "I can't do that in the HRMS", document cards and "which document?"
replies arrive only as `status` + `done`. So **always render the final message from `done`**, never from the streamed pieces.

### How to implement

1. Use the browser's native `fetch` with `response.body.getReader()` and `TextDecoder`. Don't use `EventSource` (it can't POST a
   body), and don't add any npm package. Native `fetch` also keeps our HttpClient interceptors (auth headers, the support capture
   interceptor) out of this call, the same as `SKIP_SUPPORT_CAPTURE` does now. TARS's endpoint needs no HRMS token.
2. Parser: add chunks to a buffer, normalise `\r\n` to `\n`, split on `\n\n`. In each block, read the `event:` line and join the
   `data:` lines, then `JSON.parse` the data. If the connection ends without `done`/`error`, treat it as a network failure.
3. State: `asking` (composer disabled, as today), `phase` (`'searching' | 'writing' | null`), and `live` (the assistant turn being
   filled, or null). Create `live` on the first `delta`/`step`, push it into the chat array and update its `text` / `liveSteps` in
   place. On `done`, swap it for the final turn (or push the final turn if no text was streamed).
4. Change detection: events arrive outside HttpClient, so call `ChangeDetectorRef.markForCheck()` after each event (needed if the
   component is OnPush or the app is zoneless). Keep auto-scrolling to the bottom when text or a step arrives.
5. Timeouts: an `AbortController`; abort after 30 s with no event or 90 s in total, then show the existing "That took too long…"
   message with Try again.
6. Closing the window and destroying the component (`ngOnDestroy`) abort the request. After a close, show "The answer was stopped
   because the window was closed. Tap Try again to ask again." with the Try again button.
7. Keep the current behaviour for network failures: one silent retry after 1.5 s if nothing was shown yet, then a failure message
   with Try again (the question is kept). Keep the 429 message.
8. History sent with the next question uses the final answer text (from `done`), never partial text, and never failed turns.
9. Copy button: copy the final answer only (hide it or disable it while streaming).
10. Accessibility: the chat container keeps `aria-live="polite"`. Don't announce every delta separately; the final message is
    enough.

The reference code is in TARS's `hrms-integration-kit/support-header-widget.component.ts` (methods `streamQuestion`,
`onStreamEvent`, `liveTurn`, `endStream`, `failTurn`, `sendQuestionClassic`). Adapt it to our component's names and template; don't copy its
template or styles over ours.

### Styling

Use our existing chat styles. The status text sits next to the typing dots in the muted secondary text colour, 12px. Streamed
steps use the same numbered-step style as final steps. No new colours. Check light and dark if the HRMS has both.

### Check before you finish

- `ng build` (or our build command) passes with no new warnings.
- In the browser, with TARS running: ask "How do I create a cluster?" on the Cluster Master page. The status shows, the answer
  sentence grows, steps appear one by one, then the source chips and "Still stuck? Report a bug" appear. The final card looks
  exactly like before.
- Ask "What is the weather today?": you get the "Outside my knowledge" card, with no partial text before it.
- Ask "Give me the SOP of cluster master": the document card appears, with no partial text.
- Ask "Can you create a cluster for me?": the "I can't perform actions…" reply appears.
- Close the window halfway through an answer: the request stops (DevTools → Network shows it cancelled) and Try again works.
- Stop TARS and ask: the existing "could not reach the support service" message and Try again appear.
- DevTools → Network: `ask/stream` shows type `fetch` and grows over time (EventStream / response preview), not one instant blob.
- Point the app at an TARS without the stream endpoint (or temporarily change the path to `/ask/stream-x` to force a 404 with no JSON
  error): the chat falls back to `/ask` and still answers.

Report what you ran and what you saw. Don't claim a check you didn't run.
