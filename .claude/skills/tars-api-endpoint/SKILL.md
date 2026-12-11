---
name: tars-api-endpoint
description: Add or change a TARS REST endpoint contract-first. Use when the user wants a new API route in backend/Tars.Api, a changed response or status code, or to wire an Angular service method to an endpoint. Updates docs/sdd/API.md first, then controller, service, repository, api.service.ts and models.ts, then builds both apps.
argument-hint: <endpoint, e.g. "PATCH /api/tickets/{code}/assignee">
---

# tars-api-endpoint — contract-first endpoint recipe

## When to use this skill
- New REST endpoint, or a change to path, shape, validation or status codes of an existing one.
- Connecting a frontend call to an endpoint.

## Instructions
1. **Read:** `CLAUDE.md`, `.claude/rules/04-backend-style.md`, `docs/sdd/API.md`. Open the nearest existing controller in `backend/Tars.Api/Controllers/` and copy its style (`ApiControllerBase`).
2. **Contract first:** add/change the row in `docs/sdd/API.md`: method + path, request body, response body, every status code (200/201/202/400/404/409), who calls it (Support UI, HRMS widget, email link).
3. **Plan** the files: `Controllers/<X>Controller.cs`, `Services/*` if there is workflow logic, `Data/<X>Repository.cs` (parameterised Dapper), `Models/Dtos.cs`, `database/schema.sql` (idempotent) if storage changes, `frontend/tars-ui/src/app/core/api.service.ts` + `models.ts`. Wait for GO if more than one file changes.
4. **Implement backend.** Validate input, return clear errors, never log secrets.
5. **Build:** `dotnet build backend/Tars.Api` (if the running API locks `bin/`: `dotnet build backend/Tars.Api -o <temp dir>`).
6. **Smoke test:** call it with `curl.exe` or Swagger (`http://localhost:5055/swagger`) against a running API, and check the rows with the `tars-sql` MCP tools (`tars_sql_query`, `tars_ticket`).
7. **Frontend:** add the typed method to `api.service.ts` (keep existing signatures), types to `models.ts`; components never call `HttpClient` directly. `npm run build`.
8. **Record:** `docs/sdd/CHANGELOG.md` line, DECISIONS row if you chose between options.

## Report
- Contract rows changed, files touched, build + smoke-test commands and results, what was not checked.
