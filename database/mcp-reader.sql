-- TARS: read-only database user for the development SQL MCP server (tools/mcp/tars-sql).
-- Idempotent. Run once after database\schema.sql:
--   sqlcmd -S "<server>" -E -C -b -i database\mcp-reader.sql
--
-- The MCP server connects with your Windows login and then runs every query as this user
-- (EXECUTE AS USER ... WITH NO REVERT). It has no login and can only SELECT, so INSERT, UPDATE,
-- DELETE, DDL and EXEC fail inside SQL Server whatever the query text says.
USE TarsChatbotStudioDb;
GO

IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'tars_mcp_reader')
    CREATE USER tars_mcp_reader WITHOUT LOGIN;
GO

ALTER ROLE db_datareader ADD MEMBER tars_mcp_reader;

-- Secrets never reach the model: encrypted AI provider keys and encrypted/hashed project API keys.
DENY SELECT ON dbo.AiProviderSettings (ApiKeyEnc) TO tars_mcp_reader;
DENY SELECT ON dbo.Projects (ProjectApiKeyEnc, ProjectApiKeyHash) TO tars_mcp_reader;
GO

SELECT N'tars_mcp_reader ready' AS Result;
