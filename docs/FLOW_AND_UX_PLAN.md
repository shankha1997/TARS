# Flow & UX Plan — TARS (AI Support, BRD RAG Triage & QA Verification)

## 1. Product in one sentence
HRMS users report issues from a header button; the agent matches the page to a **Module**, retrieves the module's **BRD/PRD** rules (RAG), triages the issue with Gemini (Expected / Change Request / Bug), **reproduces read-only bugs with Playwright** (auto-login with the project's test credentials), and drives the fix through developer and reporter confirmation by email.

## 2. First-run journey (everything starts empty)
```
① Teams & Leads ─► ② Project Master ─► ③ Modules & BRDs ─► ④ HRMS API & Kit ─► ⑤ Support Tickets
   (who gets mail)     (base URL + test login)  (route → BRD chunks)   (connect HRMS)       (live triage)
```
| Step | Screen | Empty state CTA | Done when |
|---|---|---|---|
| 1 | `/teams` | "Create your first team" | ≥1 team with a lead and members |
| 2 | `/projects` (default route) | "Create your first project" (prompts for team if none) | Project code, base URL, test login saved |
| 3 | `/modules` | No project → "Go to Project Master"; else "Add a module" | Module has route pattern + indexed BRD |
| 4 | `/integration` | Contract + snippets always visible; test modal needs a project | First issue accepted (202) |
| 5 | `/tickets` | No project → "Go to Project Master"; else "Send a test issue" | Tickets flow through the state machine |

The sidebar shows a **setup checklist** (Teams → Projects → Modules with BRD) with live counts from `GET /api/dashboard/summary`.

## 3. Information architecture
```
Sidebar (248px)
├─ SETUP       Project Master /projects · Teams & Leads /teams · Modules & BRDs /modules
├─ OPERATIONS  Support Tickets /tickets  →  Ticket detail /tickets/:ticketCode
└─ CONNECT     HRMS API & Kit /integration
Standalone     Developer Fix Confirmation /dev-verify/:ticketCode (focused layout, linked from email)
Backend HTML   /api/tickets/:code/user-confirm (reporter 2-click result page)
```
Top bar (60px): breadcrumb + page title · setup status (`N projects · N modules`) · contextual primary action (e.g. "New project").

## 4. Ticket state machine
```
New ─► Analyzing ─┬─► ExpectedBehaviorClosed                      (reporter emailed BRD rule)
                  ├─► ChangeRequestRouted                         (Team Lead emailed)
                  ├─► SupportTool ─► read-only page check ─┬─► SupportToolIssue   (page works or check could not run; reporter told to retry, no dev email)
                  │                                        └─► AwaitingFix        (page check failed: triage becomes Bug, developers emailed — read-only bug track from here)
                  ├─► Bug+ReadOnly ─► Reproducing ─┬─► AwaitingFix ─(dev reply "Fixed")─► RetestQueued ─► Retesting ─┬─► Closed
                  │                                └─► NeedsMoreInfo (also: offline triage could not read the screenshot of a vague report) └─► Escalated (Lead)
                  └─► Bug+WriteDestructive ─► AwaitingFix ─(Dev Verify page)─► PendingUserConfirm ─┬─► Closed  ("Yes, it works")
                                                                                                    └─► Escalated ("Still broken") ─(new dev fix)─► PendingUserConfirm
                      Write track is strictly in order (spec write-bug-confirmation-order): dev confirm only from AwaitingFix / NeedsMoreInfo /
                      Escalated; the reporter's answer (email link, or recorded by support on the ticket page) only in PendingUserConfirm;
                      Closed only by a reporter answer. No reporter email → no email sent; support records the answer.
Dev reply "NeedInfo" ─► NeedsMoreInfo · Dev reply "WontFix" ─► WontFix · unhandled failure ─► Error
```
Lifecycle stepper per track:
- Expected: Received → Analyzed → Closed (per BRD)
- Change request: Received → Analyzed → Routed to Lead
- Support tool: Received → Analyzed → Support tool issue · closed (a failed page check switches the ticket to the read-only bug track)
- Read-only bug: Received → Analyzed → Reproduced → Awaiting fix → Retest → Closed / Escalated
- Write bug: Received → Analyzed → Awaiting fix → Dev confirmed → Reporter confirmed → Closed / Escalated

## 5. AI touchpoints (exactly six)
1. BRD chunk embedding (`gemini-embedding-001`, batched) on upload
2. Ticket query embedding for Top-5 retrieval (scoped to matched module)
3. Multimodal 3-way triage JSON (`TriageModel` → `FallbackModels`, 10 s backoff on 429/503)
4. Developer reply intent (`EmailClassifierModel`: Fixed / NeedInfo / WontFix)
5. BRD page OCR on upload, only for PDF pages with no usable text layer (scanned or garbled): 4 pages per request as a mini-PDF, structured JSON, `OcrModel` → `FallbackModels`, capped by `MaxOcrPagesPerUpload` (added 2026-11-28, spec `docs/sdd/specs/brd-reader.md`)
6. Process-guide answers (support window **Ask a question**): grounded JSON answer from the project's top BRD/PRD excerpts, only when retrieval passes `Knowledge:MinScore`; otherwise the out-of-knowledge message without a model call (`Knowledge:AnswerModel` → `FallbackModels`; spec `docs/sdd/specs/process-guide.md`)

## 6. Playwright run (read-only bugs, retests)
1. New context (load `auth/{CODE}-auth.json` if present) → open `PageUrl` **without** recording.
2. Login detected (URL contains `login`, matches `LoginUrl`, or visible password field) → go to `LoginUrl` if needed → fill test username/password → submit → wait ≤10 s → save storage state.
3. Only then attach `Response` / `RequestFailed` / `Console` listeners → navigate cleanly to `PageUrl` → run steps (`goto`, `click`, `fill`, `selectOption`, `assertDropdownNotEmpty`, `assertVisible`).
4. Flag non-2xx XHR/fetch, network failures, and `200` with empty lists → cURL + 500-char preview → screenshot → `VerificationRun`.

## 7. Design tokens

Replaced on 2026-11-28 by the Sushi design system (light + dark, DM Sans, Sushi red accent, teal focus): see [DESIGN.md](DESIGN.md) and `frontend/tars-ui/src/styles.scss`.

## 8. Interaction rules
- Create/Edit Team, Project (incl. credentials) and Module happen in **right slide-over drawers**; destructive actions confirm in a modal.
- Test password: eye toggle, helper text ("used only for Playwright auto-login"), never shown in lists (`Configured` / `Not set`), blank on edit keeps current, explicit "Clear" option.
- BRD upload: dashed dropzone (`.pdf .docx .md .txt`), spinner while embedding, chunk-count pill, "View indexed chunks" drawer.
- Ticket detail: stepper, description, violated BRD rule callout, dark cURL terminal with copy + status badge + expandable response, screenshots with lightbox, verification run timeline; right rail with metadata and the action panel (Simulate developer reply for read-only, Dev verification link for write-destructive).
- Toasts (top-right) for every create/update/delete/upload/copy/error; skeleton loaders during fetches; lists auto-refresh while tickets are in flight.
