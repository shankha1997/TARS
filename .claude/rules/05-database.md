---
paths:
  - "database/**"
  - "backend/**/Data/**"
---

# Database Rules (SQL Server, SupportAgentDb)

## Idempotent Schema Script
- **Rule:** `database/schema.sql` must stay safe to re-run on an existing database: create tables only `IF OBJECT_ID(...) IS NULL`, add columns only `IF COL_LENGTH(...) IS NULL`, add indexes only if missing. Never drop or rename in it.
- **Example:** New column: add it to the `CREATE TABLE` block **and** an `IF COL_LENGTH(N'dbo.SupportTickets', N'AssigneeEmail') IS NULL ALTER TABLE ... ADD ...` line in the upgrade section.

## No Seed Data in Schema
- **Rule:** Tables start empty. Demo data, if ever needed, goes in a separate script that is clearly named and never run automatically.

## Secrets in Columns
- **Rule:** `Projects.TestPassword` and `SupportTickets.ReporterAuthTokenEnc` are secrets. The MCP reader is denied them (`database/mcp-reader.sql`). A new secret column must be added to that DENY list in the same change.

## Instance
- **Rule:** Only `localhost\MSSQLSERVER01`. Run scripts with `sqlcmd -S "localhost\MSSQLSERVER01" -E -C -b -i <file>`.
