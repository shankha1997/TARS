# Prompt for the HRMS application: Help assistant + "Report a bug"

Paste everything below the line into a Claude Code session opened on `D:\BERGER.HRMS\Berger.HRMS.fe.Angular`.

---

Change the HRMS header's support window so it opens on a **help assistant** that guides users through HRMS processes, with a separate **Report a bug** button for the existing bug reporter. The assistant's answers come from TARS (our support service), which only answers from the uploaded BRD/PRD documents.

## Files
- `src/app/support/support-header-widget.component.ts` — our copy of TARS's widget. **Extend it; do not replace it.** It has local changes we must keep: the native `<dialog>` with `showModal()`, `onDialogClick` backdrop close, the `(cancel)` handler, `@ViewChild('descriptionBox')` focus, and `ChangeDetectorRef` usage.
- `src/app/presentation/core/layout/dashboard-layout/components/header/header.html` (+ `header.ts`) — where the widget is used.
- Reference implementation (read it, copy the ideas, don't copy the file over ours): `D:\TARS\hrms-integration-kit\support-header-widget.component.ts`.

## Behaviour
1. Clicking the header icon opens the window on the **assistant view** (title "How can I help?", subtitle "Ask how to do something in this application. Answers come from the official process documents.").
2. The header of the window has a **Report a bug** button (bug icon + label) next to the close button. Clicking it shows the existing bug reporter **unchanged** (module, page URL, description with screenshot paste, session-sharing consent, Cancel / Submit issue, success view with ticket code). Rename its title from "Report an issue" to **"Report a bug"**. Show **← Back to help** above the title to return to the assistant (not shown on the success view).
3. Assistant view:
   - Empty state: "How can I help?" + 3 suggestion chips: "How do I raise a Territory Requisition?", "Who approves my request?", "What does this page do?". Clicking a chip asks it.
   - Chat list: user messages right-aligned in the primary colour; assistant messages left-aligned showing `answer`, then `steps` as a numbered list, then each source as "From: {moduleName} · {section}, p. {startPage}" (omit missing parts).
   - When `answered` is false: show the answer text with a small tag — "Outside my knowledge" for `reason = "outOfScope"`, "No documents yet" for `reason = "noDocuments"` — on a soft amber background. Never add any text of our own that answers the question.
   - Under answered (and failed) assistant messages: link **"Still stuck? Report a bug"** → switches to the bug reporter and pre-fills the description with `I asked: "<last question>"` + a new line + `What happened: ` (only if the description is empty).
   - Footer: one-line input "Type your question…" (max 1000 chars) + **Ask** button. Enter sends. Disable Ask while a question is in flight or the text is shorter than 3 characters. Handle Enter in `(keydown.enter)` on the input (don't rely on implicit form submit — it is skipped while the button is still disabled after fast typing).
   - Typing indicator (three dots) while waiting; auto-scroll to the newest message; keep the conversation while the page stays open (reopening continues it).
   - On open, focus the question input when the assistant view is shown, and keep the existing `descriptionBox` focus when the bug reporter is shown.
4. Errors (show as an assistant message with a soft red background, no toast):
   - status 0 → "I could not reach the support service. Please try again in a moment."
   - 429 → "You have asked a lot of questions in a short time. Please wait a minute and try again."
   - timeout (use rxjs `timeout(45000)`) → "That took too long to answer. Please try again."
   - other → `error.error?.error` or "Something went wrong while answering. Please try again."

## API (TARS)
`POST {apiUrl}/api/hrms/knowledge/ask` — send with `new HttpContext().set(SKIP_SUPPORT_CAPTURE, true)` so the capture interceptor ignores it (same as the issue submit).

Request:
```json
{
  "projectCode": "<[projectCode] input, e.g. BERGER_HRMS>",
  "question": "How do I raise a Territory Requisition?",
  "moduleName": "<same module name the bug reporter shows>",
  "routePath": "<router.url without query/hash>",
  "pageUrl": "<window.location.href>",
  "history": [ { "role": "user", "text": "..." }, { "role": "assistant", "text": "..." } ],
  "reporterEmail": "<[reporterEmail] or null>",
  "reporterRole": "<[reporterRole] or null>"
}
```
`history` = the last 6 non-failed messages before the new question, oldest first. Never send tokens, screenshots, storage or API calls to this endpoint.

Response 200:
```json
{
  "queryId": 12, "answered": true, "outOfScope": false, "reason": "answered",
  "answer": "Short answer.", "steps": ["Open …", "Select …"],
  "sources": [ { "moduleName": "Territory Requisition", "section": "3.1 Raise a requisition", "startPage": 2, "endPage": 2 } ],
  "mode": "gemini"
}
```
`reason` is `answered | outOfScope | noDocuments`. Other codes: 400 validation, 404 unknown projectCode, 409 project inactive, 429 rate limit (`{ "error": "..." }`).

## Inputs and wiring
- Add `@Input() showAsk = true;` and `@Input() defaultTab: 'ask' | 'report' = 'ask';` (`showAsk = false` → the window opens straight on the bug reporter, no Back link, no Report a bug button needed).
- In `header.html` change the tooltip from "Report an issue" to **"Help & support"**; keep `[hrmsTooltipDisabled]="supportWidget.open"` and all current bindings. Update the comment above it.
- Change the trigger button's `aria-label`/title to "Help and support". Keep the existing icon size and header styling; you may swap the icon for a question-mark-in-circle icon.

## Styling
Use the widget's existing `--sa-*` CSS variables (surface, surface-2, text, text-2, border, primary, primary-text) so it follows our light/dark themes. Chat area height `min(420px, calc(100vh - 230px))`, scrolls inside the dialog body only (no second scrollbar on the page). Bubbles max 88% width (94% under 560 px), `overflow-wrap: anywhere`. Respect `prefers-reduced-motion` for the typing dots.

## Don't
- Don't change the bug reporter's capture logic, payload or endpoint (`/api/hrms/issues`).
- Don't call any AI service directly from the HRMS; only TARS's endpoint.
- Don't add npm packages.

## Verify
1. `ng build` passes with strict templates.
2. Run the HRMS locally (TARS API on http://localhost:5055) and open any page:
   - The window opens on "How can I help?"; **Report a bug** opens the existing form; **← Back to help** returns; submitting a bug still creates a ticket.
   - "What is the weather today?" → "Outside my knowledge" reply.
   - If TARS has no BRD for `BERGER_HRMS` yet → "No documents yet" reply. (In TARS: Modules & BRDs → project BERGER_HRMS → add e.g. module "Territory Requisition" with route `/territory/requisition/**` → upload its BRD; then "How do I raise a Territory Requisition?" returns steps with "From: Territory Requisition …".)
   - Follow-up "who approves it?" answers in context; Enter sends; Esc and backdrop click still close the dialog.
3. Check light and dark themes and a 375 px wide window.
