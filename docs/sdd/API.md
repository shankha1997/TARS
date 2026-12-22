# API.md — TARS Chatbot API Studio Contract

Base URL (dev): `http://localhost:5055` · Swagger: `/swagger` · JSON (`camelCase`) · Errors: `{ "error": "..." }`.

## Public endpoint (the only one other apps call)
Authentication: `X-Project-Api-Key: tars_pk_...` or `Authorization: Bearer tars_pk_...`. Missing or invalid keys return `401`. The internal Playground header `X-Tars-Playground: 1` replaces the key only for requests from the machine running TARS.

| Method & Path | Request | Response | Codes |
|---|---|---|---|
| `POST /api/v1/projects/{projectCode}/chat/stream` | `{ question, sessionId?, voice? (default false), documentName?, modelOverride? ("auto" = per-question model, spec `specs/auto-model.md`), analysisMode?, includeImages?, history? }` | `text/event-stream` | 200 stream · 400 · 401 · 404 · 409 · 429 |

Events, in order: `status {phase}`, `delta {text}`, `step {index, text}`, `images {images}`, `sources {sources}`, `reset {}` (discard the text so far), `done` (`{ sessionId, messageId, inScope, reason, answer, steps[], images[], sources[], documents[], modelUsed, analysisMode, usage, latencyMs, topScore, intent, candidates }`), or `error {error}`.
With `voice: true` and `inScope: true`, one more event follows `done`: `audio { messageId, audioBase64 (MP3), contentType, durationSec, segments[{ index, stepNumber (0 = intro), text, startSec, endSec, imageIds[] }] }`, or `audio_error {error}`. Read until the stream closes. Spec: `specs/open-source-voice-agent.md`.

**Links inside an answer** (not endpoints to integrate; signed and short-lived): `GET /api/v1/doc-images/{token}` (30 min) and `GET /api/v1/documents/{token}` (15 min) → file · 404 · 410 · 429.

# Studio routes (used by the TARS UI only)
Not in Swagger. They answer only requests from the machine running TARS (`403` otherwise) unless `App:AllowRemoteStudio` is true. Without a Supabase connection, routes that need the database return `503`.

## Dashboard & Telemetry
| Method & Path | Caller | Request | Response | Codes |
|---|---|---|---|---|
| `GET /api/dashboard/summary` | UI | — | `{ projects, activeProjects, documents, chunks, images, chatSessions, chatMessages, vectorStore, ai, todayUsage }`; `ai` = `{ hasApiKey, isValidated, isMock, defaultModel, defaultAnalysisMode, quotaTier, voiceEnabled }` (`voiceEnabled`: ElevenLabs key configured, spec `answer-narration.md`) | 200 |
| `GET /api/vector/settings` | UI | — | `{ provider, enabled, endpoint, collectionName, hasToken, tokenLast4, tokenSource, isValidated, lastValidatedAt }` (`provider: "Supabase pgvector"`) | 200 |
| `GET /api/vector/verify` · `POST /api/vector/verify` | UI / Probe | — | Read-only PostgreSQL + `pgvector` extension probe → `{ connected, collectionCount, collections[], collectionExists, endpoint, collectionName, errorCategory?, blockedStep?, message? }` | 200 |
| `GET /api/usage/summary?projectId=&days=7` | UI | optional `projectId`, `days` (1–90) | `{ quotaTier, activeModel, totalRequests, totalTokens, errorCount, avgLatencyMs, models[], dailySeries[], byProject[] }` | 200 |
| `GET /api/analytics?days=7&projectId=` | UI | `days` one of 1, 7, 30, 90 (1 = last 24 h, hourly); optional `projectId` | `{ range, overview{ current, previous }, series[], heatmap[], byModel[], byOperation[], byProject[], byStatus[], chat{ grounded, refused, reasons[], scoreBuckets[], byMode[], bySource[], sessionLengths[], avgAnswerTokens, avgAnswerLatencyMs }, knowledge{ uploads, byStatus[], pages, ocrPages, skippedPages, chunks, byEmbeddingMode[], totalBytes, avgBytes, perProject[] }, recentErrors[] }` | 200 · 400 |

## AI Provider Settings (`/api/settings/ai`)
| Method & Path | Caller | Request | Response | Codes |
|---|---|---|---|---|
| `GET /api/settings/ai` | UI | — | `{ provider, hasApiKey, apiKeyLast4, isValidated, lastValidatedAt, isMock, defaultModel, defaultAnalysisMode, embeddingModel, quotaTier, modelLimits, availableModels[], analysisModes[] }` | 200 |
| `PUT /api/settings/ai` | UI | `{ apiKey?, clearApiKey?, defaultModel?, defaultAnalysisMode?, embeddingModel?, quotaTier?, modelLimits? }` | Updated `AiSettingsDto` | 200 · 400 |
| `POST /api/settings/ai/validate` | UI | `{ apiKey? }` | Live check against `GET https://generativelanguage.googleapis.com/v1beta/models` → `{ valid, message, apiKeyLast4, checkedAt, discoveredModels[] }` | 200 |
| `GET /api/settings/supabase` | UI | — | `{ connected, source: "settings"|"env"|null, projectUrl, host, keyLast4 }` (never the key or password; makes no database call) | 200 |
| `PUT /api/settings/supabase` | UI | `{ projectUrl, secretKey, connectionString }` | Checks Storage and Postgres, installs the schema in an empty project, then saves → `{ valid, message, schemaInstalled }`; nothing is saved when `valid` is false | 200 · 400 |
| `POST /api/settings/supabase/validate` | UI | — | Checks the connection in use → same shape | 200 |
| `DELETE /api/settings/supabase` | UI | — | Forgets the saved connection (falls back to `.env`) → settings | 200 |
| `GET /api/settings/voice` | UI | — | `{ hasApiKey, apiKeySource: "settings"|"env"|null, apiKeyLast4, isValidated, lastValidatedAt, storedKeyUnreadable, voiceId, modelId }` (ElevenLabs, spec `answer-narration.md` AC-8) | 200 |
| `PUT /api/settings/voice` | UI | `{ apiKey?, clearApiKey? }` | Updated voice settings | 200 · 400 |
| `POST /api/settings/voice/validate` | UI | `{ apiKey? }` (blank = test the key in use) | 2-character TTS call → `{ valid, message, apiKeyLast4, checkedAt }` | 200 |

## Projects & API Keys (`/api/projects`)
| Method & Path | Caller | Request | Response | Codes |
|---|---|---|---|---|
| `GET /api/projects` · `GET /api/projects/{projectId}` | UI | — | `ProjectDto[]` / `ProjectDto` (never exposes plaintext API key) | 200 · 404 |
| `POST /api/projects` | UI | `{ projectCode, projectName, description?, defaultModel?, defaultAnalysisMode, strictnessThreshold, includeVisualExamples, isActive }` | `{ project, apiKey }` (`tars_pk_...`) | 201 · 400 · 409 |
| `PUT /api/projects/{projectId}` | UI | Same as `POST` | `ProjectDto` | 200 · 400 · 404 · 409 |
| `GET /api/projects/{projectId}/api-key` | UI | — | `{ projectId, projectCode, apiKeyPrefix, apiKey }` (DPAPI-decrypted for owner copy) | 200 · 404 · 409 |
| `POST /api/projects/{projectId}/rotate-api-key` | UI | — | `{ projectId, projectCode, apiKeyPrefix, apiKey }` | 200 · 404 |
| `DELETE /api/projects/{projectId}` | UI | — | — | 204 · 404 |
| `POST /api/projects/{projectId}/vector/sync` | UI | — | `VectorSyncResultDto` | 200 · 404 · 409 |
| `POST /api/projects/{projectId}/reindex-documents?fileName=` | UI | optional `fileName` | `ReindexDocumentsResultDto` | 200 · 404 |

## Knowledge Base Documents (Module-Independent)
| Method & Path | Caller | Request | Response | Codes |
|---|---|---|---|---|
| `GET /api/projects/{projectId}/documents` | UI | — | `ProjectDocument[]` (`fileName`, `chunkCount`, `imageCount`, `pageCount`, `ocrPages`, `embeddingMode`, `uploadedAt`, `hasFile`) | 200 · 404 |
| `POST /api/projects/{projectId}/documents` | UI | Multipart `file` (`.pdf .docx .md .txt`, ≤ 30 MB) | `BrdUploadResultDto` (`chunkCount`, `imagesExtracted`, `embeddingMode`, `pageCount`, `ocrPages`, `warnings[]`) | 200 · 400 · 404 |
| `POST /api/projects/{projectId}/documents/batch` | UI | Multipart `files[]` (1–50 files altogether, ≤ 30 MB each) | `BatchBrdUploadResultDto` (`totalFiles`, `uploadedCount`, `failedCount`, `totalChunks`, `totalImages`, `results[]`, `errors[]`) | 200 · 400 · 404 |
| `DELETE /api/projects/{projectId}/documents?fileName=` | UI | `fileName` | — | 204 · 400 · 404 |
| `GET /api/projects/{projectId}/chunks?documentName=` | UI | optional `documentName` | `ChunkDto[]` | 200 · 404 |
| `GET /api/projects/{projectId}/images?documentName=` | UI | optional `documentName` | `ModuleImageDto[]` (with fresh signed `url`) | 200 · 404 |
| `GET /api/projects/{projectId}/uploads` | UI | — | `BrdUploadLogDto[]` | 200 · 404 |
| `POST /api/vector/sync` | UI | — | `VectorSyncResultDto` | 200 · 409 |

## Chat History (`/api/chat-history`)
| Method & Path | Caller | Request | Response | Codes |
|---|---|---|---|---|
| `GET /api/chat-history?projectId=&search=&source=&page=1&pageSize=30` | UI | query filters | `ChatSessionPageDto` (`items[]`, `totalCount`, `page`, `pageSize`) | 200 |
| `GET /api/chat-history/{sessionId}` | UI | — | `ChatSessionDetailDto` (`session`, `messages[]` with freshly re-signed image & document URLs) | 200 · 404 |
| `PATCH /api/chat-history/{sessionId}` | UI | `{ title }` | — | 204 · 400 · 404 |
| `DELETE /api/chat-history/{sessionId}` | UI | — | — | 204 · 404 |
| `DELETE /api/chat-history?projectId=` | UI | optional `projectId` | `{ deleted }` | 200 |
| `POST /api/chat/narration` | UI | `{ sessionId, messageId }` | `{ messageId, audioBase64 (MP3), contentType, durationSec, segments[{ index, stepNumber (0 = intro), text, startSec, endSec, imageIds[] }] }` via ElevenLabs TTS with timestamps; cached in memory per message (spec `answer-narration.md`) | 200 · 400 · 404 · 502 · 503 |
