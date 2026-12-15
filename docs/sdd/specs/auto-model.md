# Spec: Auto model choice

**Status:** Done · **Owner:** TARS · **Date:** 2026-12-15

## 1. Problem
The Playground model picker makes the user choose one Gemini model for every question. Picking a pro model burns its small daily quota (Hydrogen: 100 RPD on the free tier) on simple lookups; picking Flash-Lite gives thinner answers on hard questions.

## 2. Users & scenarios
- As a Playground user, I want an "Auto" model so simple lookups cost the cheapest quota and hard questions still get a pro model.

## 3. Acceptance criteria
- **AC-1** The model picker lists "Auto · Saves quota · Pro when needed" first; new and resumed chats start on Auto. With Auto selected the Effort buttons are disabled (none selected), the picker button reads "Auto" and the hint says "Auto picks effort per question".
- **AC-2** With `modelOverride: "auto"`, the server picks effort and model per question from its wording alone (`AutoModelRouter`, before retrieval); `analysisMode` in the request is ignored:
  - Hard (the question says compare / difference / vs / why / edge cases / exceptions / all conditions|rules|cases|roles / impact / analyse / audit / trade-offs) → Deep effort + `gemini-4-hydrogen`
  - Normal (step-seeking, detail/explain/overview wording, or more than 12 words) → Balanced + `gemini-3.8-flash`
  - Simple (otherwise) → Fast + `gemini-3.5-flash-lite`
- **AC-3** A model in cooldown, or with less than 10 % of its daily requests left, is skipped for the next in line (Hard: Pro → Flash → 3.6 Flash → Lite; Normal: Flash → 3.6 Flash → Lite → Pro; Simple: Lite → Flash → 3.6 Flash). The existing Gemini fallback chain still applies after that.
- **AC-4** Retrieval (TopK, section family, visuals, prompt) follows the effort Auto picked; with any other model it follows the user's effort as before.
- **AC-5** The answer footer shows `Auto · <model that answered>`; `modelUsed` in the API response is the real model.

## 4. Ticket lifecycle impact
None.

## 5. API contract changes
`POST /api/v1/projects/{projectCode}/chat` (and the Playground stream): `modelOverride` accepts `"auto"`. Response unchanged.

## 6. Data changes
None. Reads today's request counts from `api_usage_logs` (one query, only when Auto).

## 7. UI
Model-effort picker gains the Auto row and disables Effort while Auto is selected; Playground default model is Auto. Light + dark checked at 1366px.

## 8. Emails & AI
No new AI touchpoint: no extra Gemini call; classification is local rules.

## 9. Security & safety
None.

## 10. Out of scope
Learned routing, per-project Auto tuning, "retry with pro if the answer looks weak" (would add a second call).

## 11. Open questions / assumptions
- **Assumption:** retrieved document/excerpt counts are not used: every HRMS question pulls ~8 documents, so they did not separate easy from hard.

## 12. Verification plan
`dotnet test` (`AutoModelRouterTests`); Playground on HRMS: "What is territory requisition?" logs `Auto model: Simple question -> gemini-3.5-flash-lite`; a "Compare … difference …" question logs `mode Deep` and `Hard question -> gemini-4-hydrogen`; the simple one logs `mode Fast`.
