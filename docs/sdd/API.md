# API.md — TARS REST contract

Base URL (dev): `http://localhost:5055` · Swagger: `/swagger` · JSON, camelCase · Errors: `{ "title" | "message", "status" }` with a readable message.
Callers: **UI** = Support UI (Angular), **HRMS** = the HRMS widget/interceptor, **Mail** = links inside emails.

> Contract first: change this file before the code (rule `.claude/rules/01-workflow.md`).

## Dashboard
| Method & path | Caller | Request | Response | Codes |
|---|---|---|---|---|
| `GET /api/dashboard/summary` | UI | — | counts (teams, projects, modules, openTickets…), `mockGemini`, `mailEnabled` | 200 |

## HRMS intake
| Method & path | Caller | Request | Response | Codes |
|---|---|---|---|---|
| `GET /api/hrms/modules?projectCode=` | HRMS (report form "Not this page? Change") | `projectCode`* | `[{ moduleName, routePattern }]` (names and routes only) | 200 · 404 unknown projectCode · 409 project inactive |
| `POST /api/hrms/issues` | HRMS | `projectCode`*, `description`* (≥5), `moduleName`, `routePath`, `pageUrl`, `reporterEmail`, `reporterRole`, `screenshotBase64` (≤10 MB), `consoleErrors[]`, `recentApiCalls[]` (≤10), `authToken`, `authTokenStorageKey`, `authTokenStorage`, `authStorageSnapshot` (full `localStorage` + `sessionStorage`, ≤1 MB per value / 4 MB total; sent whenever the reporter consents, even without a token; encrypted, never returned), `pageContext` (`screenTitle`, `breadcrumb[]` ≤10, `dialogs[]` ≤5 of `{ title, component, openedFrom }`; titles only, no form values), `userJourney[]` (≤60, oldest first: `{ at, type: navigate\|click\|input\|select\|dialog\|api\|error\|toast, route, label?, selector?, tag?, value?, method?, url?, status?, dialog? }`; typed text masked as `[typed N chars]`, no passwords) — spec `specs/user-journey-and-full-storage.md` | `{ ticketId, ticketCode, status, trackingUrl }` | 202 accepted · 400 validation · 404 unknown projectCode · 409 project inactive |
| `POST /api/hrms/knowledge/ask` | HRMS (support window, Ask tab) | `projectCode`*, `question`* (3–1000 chars), `moduleName`, `routePath`, `pageUrl`, `history[]` (≤6 × `{ role: user\|assistant, text ≤2000 }`), `reporterEmail`, `reporterRole` | `{ queryId, answered, outOfScope, reason: answered\|outOfScope\|noDocuments\|document\|documentNotFound\|documentUnavailable\|actionUnsupported\|clarify, intent: how_to\|information\|execute_action\|document_request\|action_status\|clarify, answer, steps[], sources[{ moduleName, section, startPage, endPage, documentName }], attachments[{ documentName, moduleName, contentType, sizeBytes, downloadUrl, expiresAt }], candidates[{ documentName, moduleName }], mode: gemini\|mock }` (`documentName` = file name of the source document, e.g. "Cluster Master - SOP.pdf"; added 2026-11-29, spec `specs/knowledge-accuracy.md`; intent/attachments/candidates added 2026-11-30, spec `specs/assistant-intents-and-documents.md`) | 200 · 400 validation · 404 unknown projectCode · 409 project inactive · 429 rate limit (20/min per IP) |
| `POST /api/hrms/knowledge/ask/stream` | HRMS (support window, Ask tab; kit since 2026-11-30) | same body as `/ask` | `200 text/event-stream`: `status {phase: searching\|writing}` · `delta {text}` · `step {index, text}` · `reset {}` · `done` = the `/ask` response object · `error {error}`; model text is streamed only for in-scope how_to/information/clarify answers (spec `specs/assistant-streaming.md`) | 200 stream · 400 · 404 · 409 · 429 (shares the `/ask` limit), all JSON errors before the stream starts |
| `GET /api/hrms/documents/{token}` | HRMS (help chat attachment link) | signed token from `attachments[].downloadUrl` (15 min, one file of one module of one project) | the original uploaded file, byte for byte (`Content-Disposition: inline; filename=…`, `Cache-Control: private, no-store`) | 200 · 404 invalid token / document gone · 410 expired · 429 rate limit |

## Projects
| Method & path | Caller | Request | Response | Codes |
|---|---|---|---|---|
| `GET /api/projects` | UI | — | `Project[]` (no passwords; `hasPassword`, `authStateExists`) | 200 |
| `GET /api/projects/{projectId}` | UI | — | `Project` | 200 · 404 |
| `POST /api/projects` | UI | `projectCode`, `projectName`, `baseUrl`, `teamId?`, `isActive`, `loginUrl?`, `testUsername?`, `testPassword?`, `authStorageStatePath?` | `Project` | 201 · 400 · 409 duplicate code |
| `PUT /api/projects/{projectId}` | UI | same; blank `testPassword` keeps the current one, `clearPassword` clears it | `Project` | 200 · 400 · 404 · 409 |
| `DELETE /api/projects/{projectId}` | UI | — | — | 204 · 404 |

## Teams
| Method & path | Caller | Request | Response | Codes |
|---|---|---|---|---|
| `GET /api/teams` · `GET /api/teams/{teamId}` | UI | — | `Team[]` / `Team` with members | 200 · 404 |
| `POST /api/teams` · `PUT /api/teams/{teamId}` | UI | `leadName`, `leadEmail`, `teamName?` | `Team` | 201/200 · 400 · 404 |
| `DELETE /api/teams/{teamId}` | UI | — | — | 204 · 404 |
| `POST /api/teams/{teamId}/members` | UI | `memberName`, `email`, `role` (Developer \| QA Engineer …) | `TeamMember` | 201 · 400 · 404 |
| `DELETE /api/teams/{teamId}/members/{memberId}` | UI | — | — | 204 · 404 |

## Modules & BRDs
| Method & path | Caller | Request | Response | Codes |
|---|---|---|---|---|
| `GET /api/projects/{projectId}/modules` | UI | — | `ProjectModule[]`: `chunkCount`, `brdPageCount`, `brdOcrPages` are totals over the module's documents, `brdFileName`/`uploadedAt` = latest document, `documents[]` (`fileName, chunkCount, pageCount, ocrPages, embeddingMode, uploadedAt, hasFile`) | 200 · 404 |
| `POST /api/projects/{projectId}/modules` | UI | `moduleName`, `routePattern` | `ProjectModule` | 201 · 400 · 404 |
| `PUT /api/projects/{projectId}/modules/{moduleId}` | UI | same | `ProjectModule` | 200 · 400 · 404 |
| `DELETE /api/projects/{projectId}/modules/{moduleId}` | UI | — | — | 204 · 404 |
| `POST /api/modules/{moduleId}/brd` | UI | Adds the document to the module, or replaces the module's document with the same file name (case-insensitive; other documents stay); 400 when the file name is over 255 characters. multipart `file` (.pdf .docx .md .txt, ≤30 MB; bytes must match the extension; text files must be UTF-8) | `{ moduleId, fileName, chunkCount, embeddingMode, indexedAt, pageCount, ocrPages, skippedPages, warnings[] }` | 200 · 400 (unsupported, signature mismatch, not UTF-8, no text, OCR page cap exceeded) · 404 |
| `GET /api/projects/{projectId}/brd-uploads?moduleId=` | UI (Modules & BRDs → Upload history) | optional `moduleId` | `BrdUpload[]` newest first (`uploadId, moduleId, moduleName, fileName, fileSizeBytes, status Indexed\|Failed, error, pageCount, ocrPages, skippedPages, chunkCount, embeddingMode, warnings[], uploadedAt, isCurrent, isReplaced`); `isCurrent` = latest indexed upload of that file and its chunks are in use, `isReplaced` = a newer upload of the same file exists, neither = removed | 200 · 404 |
| `DELETE /api/modules/{moduleId}/documents?fileName=` | UI (Modules & BRDs → remove document) | `fileName`* (exact stored name) | — (module totals refreshed) | 204 · 400 no fileName · 404 unknown module or document |
| `GET /api/modules/{moduleId}/chunks` | UI | — | `Chunk[]` (`chunkId, chunkIndex, sectionTitle, chunkText, wordCount, startPage?, endPage?, documentName`), grouped by document | 200 · 404 |

## Tickets
| Method & path | Caller | Request | Response | Codes |
|---|---|---|---|---|
| `GET /api/tickets` | UI | — | `TicketSummary[]` | 200 |
| `GET /api/tickets/{ticketCode}` | UI | — | `TicketDetail` (ticket, runs, team, screenshots, devVerifyUrl). `ticket.triageType` may be `SupportTool` with `status` `SupportToolIssue`, and `runs[].runType` may be `SupportCheck`; such tickets also get an `Initial`/`Rerun` page-check run, and a failed page check turns them into `Bug` / `AwaitingFix` (spec `specs/support-tool-issues.md`). `userJourney[]`: the reporter's recorded steps before the report, same shape as the intake field (spec `specs/user-journey-and-full-storage.md`). `runs[].runType` may be `DevConfirm` / `ReporterConfirm` on write bugs (spec `specs/write-bug-confirmation-order.md`) | 200 · 404 |
| `POST /api/tickets/{ticketCode}/dev-confirm` | UI (dev-verify page) | `devEmail`, `isFixed`, `outcome?` (`fixed`|`notBug`, spec `specs/dev-not-a-bug.md`), `fixNote` (5–300) | `{ ticketCode, status: PendingUserConfirm }`, or for `notBug` `status: ExpectedBehaviorClosed` (any track, while AwaitingFix/NeedsMoreInfo/Escalated); reporter emailed when an email is known; adds a `DevConfirm` run | 200 · 400 · 404 · 409 wrong state: only `WriteDestructive` tickets in `AwaitingFix` / `NeedsMoreInfo` / `Escalated` (spec `specs/write-bug-confirmation-order.md`) |
| `POST /api/tickets/{ticketCode}/reporter-confirm` | UI (ticket page) | `outcome` (`fixed`\|`broken`), `recordedBy` (3–200), `note` (5–300) | `{ ticketCode, status }`: `fixed` → `Closed`, `broken` → `Escalated` (Team Lead emailed); adds a `ReporterConfirm` run "recorded by … on behalf of the reporter" | 200 · 400 · 404 · 409 not `PendingUserConfirm` (spec `specs/write-bug-confirmation-order.md`) |
| `GET /api/tickets/{ticketCode}/user-confirm?r=fixed\|broken&sig=…` | Mail | HMAC-signed query | HTML result page; adds a `ReporterConfirm` run "via the email link" | 200 · 400 bad signature · 404 · 409 |
| `POST /api/tickets/{ticketCode}/rerun` | UI | — | queued | 202 · 404 · 409 in flight |
| `POST /api/tickets/{ticketCode}/simulate-dev-reply` | UI | `text` | classification + new status | 200 · 404 · 409 |

Exact DTO fields: `backend/Tars.Api/Models/Dtos.cs` and `frontend/tars-ui/src/app/core/models.ts` (keep them in sync).
