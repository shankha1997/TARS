---
paths:
  - "database/**"
  - "backend/**/Data/**"
---

# Database Rules (SQL Server, TarsChatbotStudioDb)

## Idempotent Schema Script
- **Rule:** `database/schema.sql` must stay safe to re-run on an existing database: create tables only `IF OBJECT_ID(...) IS NULL`, add columns only `IF COL_LENGTH(...) IS NULL`, add indexes only if missing. Never drop or rename in it.
- **Example:** New column: add it to the `CREATE TABLE` block **and** an `IF COL_LENGTH(N'dbo.SupportTickets', N'AssigneeEmail') IS NULL ALTER TABLE ... ADD ...` line in the upgrade section.

## No Seed Data in Schema
- **Rule:** Tables start empty. Demo data, if ever needed, goes in a separate script that is clearly named and never run automatically.

## Secrets in Columns
- **Rule:** `AiProviderSettings.ApiKeyEnc` and `Projects(ProjectApiKeyEnc, ProjectApiKeyHash)` are secrets. The MCP reader is denied them (`database/mcp-reader.sql`). Any new secret column must be added to that DENY list in the same change.

## Stored Procedures
- **Rule:** All application data access executes `dbo.usp_*` stored procedures (`CommandType.StoredProcedure`) in `database/stored-procedures/`; zero raw inline SQL in C# repositories.

## Instance
- **Rule:** Local instance `localhost\SQLEXPRESS` (or `localhost\MSSQLSERVER01` on multi-instance hosts). Run scripts with `sqlcmd -S "localhost\SQLEXPRESS" -E -C -b -i <file>`.
