// TARS SQL MCP server (development only, read-only).
// stdio transport: stdout belongs to the protocol, so log with console.error only.
//
// Every query runs through Invoke-TarsSql.ps1 as the SELECT-only database user tars_mcp_reader
// (database/mcp-reader.sql) on TARS's local database. There is no write tool on purpose:
// schema changes go through database/schema.sql, reviewed by a person.
import { spawn } from 'node:child_process';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { McpServer } from '@modelcontextprotocol/sdk/server/mcp.js';
import { StdioServerTransport } from '@modelcontextprotocol/sdk/server/stdio.js';
import { z } from 'zod';

const here = path.dirname(fileURLToPath(import.meta.url));
const HELPER = path.join(here, 'Invoke-TarsSql.ps1');
// Pinned on purpose (same as backend appsettings.json): no environment variable or tool argument can retarget this server.
const SERVER = 'localhost\\MSSQLSERVER01';
const DATABASE = 'SupportAgentDb';

function runPowerShell(scriptPath, scriptArgs, stdinText, timeoutMs) {
  return new Promise((resolve, reject) => {
    // MCP clients may start this server with a trimmed environment. Without PATHEXT, PowerShell cannot run .exe tools.
    const env = { ...process.env, PATHEXT: /\.EXE/i.test(process.env.PATHEXT ?? '') ? process.env.PATHEXT : '.COM;.EXE;.BAT;.CMD' };
    const child = spawn('powershell.exe', ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', scriptPath, ...scriptArgs], { windowsHide: true, env });
    let stdout = '';
    let stderr = '';
    const timer = setTimeout(() => { child.kill(); reject(new Error(`Timed out after ${timeoutMs} ms`)); }, timeoutMs);
    child.stdout.on('data', (d) => { stdout += d; });
    child.stderr.on('data', (d) => { stderr += d; });
    child.on('error', (e) => { clearTimeout(timer); reject(e); });
    child.on('close', (code) => { clearTimeout(timer); resolve({ code, stdout, stderr }); });
    child.stdin.end(stdinText ?? '');
  });
}

// Captured cURLs carry the reporter's headers. Mask credentials before anything reaches the model.
const SECRET_HEADER = /(-H\s+['"]?\s*(?:authorization|authtoken|auth-token|x-auth-token|x-api-key|api-key|cookie|set-cookie)\s*:\s*)([^'"\\\n]+)/gi;
const BEARER = /\b(Bearer\s+)[A-Za-z0-9\-._~+/]+=*/g;
const JWT = /\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b/g;
export function maskSecrets(value) {
  if (typeof value === 'string') return value.replace(SECRET_HEADER, '$1***').replace(BEARER, '$1***').replace(JWT, '***jwt***');
  if (Array.isArray(value)) return value.map(maskSecrets);
  if (value && typeof value === 'object') return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, maskSecrets(v)]));
  return value;
}

async function sql(text, params = {}, maxRows = 200) {
  const { code, stdout, stderr } = await runPowerShell(HELPER, ['-Server', SERVER, '-Database', DATABASE], JSON.stringify({ sql: text, params, maxRows }), 30000);
  let response;
  try { response = JSON.parse(stdout.replace(/^﻿/, '')); } catch { throw new Error(`SQL helper returned no JSON (exit ${code}). ${stderr.trim().slice(0, 500)}`); }
  if (!response.ok) throw new Error(response.error);
  return maskSecrets(response);
}

const asText = (value) => ({ content: [{ type: 'text', text: JSON.stringify(value) }] });
const asError = (e) => ({ isError: true, content: [{ type: 'text', text: `Error: ${e.message}` }] });
const guard = (fn) => async (args) => { try { return await fn(args); } catch (e) { return asError(e); } };

const READ = { readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false };
const server = new McpServer({ name: 'tars-sql', version: '0.1.0' });

server.registerTool('tars_sql_info', {
  title: 'TARS SQL: connection info',
  description: "Which SQL Server instance and database this server reads (TARS's SupportAgentDb), the Windows login, the user queries run as, and row counts of the main tables.",
  inputSchema: {},
  annotations: READ,
}, guard(async () => asText(await sql(`
  SELECT CAST(SERVERPROPERTY('MachineName') AS nvarchar(128)) AS MachineName,
         ISNULL(CAST(SERVERPROPERTY('InstanceName') AS nvarchar(128)), N'(default)') AS InstanceName,
         CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(50)) AS Version,
         DB_NAME() AS DatabaseName, ORIGINAL_LOGIN() AS ConnectedAs, USER_NAME() AS QueryRunsAs;
  SELECT (SELECT COUNT(*) FROM dbo.Teams) AS Teams, (SELECT COUNT(ProjectId) FROM dbo.Projects) AS Projects,
         (SELECT COUNT(*) FROM dbo.ProjectModules) AS Modules, (SELECT COUNT(*) FROM dbo.ModuleDocChunks) AS BrdChunks,
         (SELECT COUNT(TicketId) FROM dbo.SupportTickets) AS Tickets, (SELECT COUNT(*) FROM dbo.VerificationRuns) AS VerificationRuns;`))));

server.registerTool('tars_sql_list_tables', {
  title: 'TARS SQL: list tables',
  description: 'Tables in the TARS database with column and row counts.',
  inputSchema: {},
  annotations: READ,
}, guard(async () => asText(await sql(`
  SELECT s.name AS SchemaName, t.name AS TableName,
         (SELECT COUNT(*) FROM sys.columns c WHERE c.object_id = t.object_id) AS Columns,
         ISNULL((SELECT SUM(p.rows) FROM sys.partitions p WHERE p.object_id = t.object_id AND p.index_id IN (0, 1)), 0) AS TableRows
  FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id ORDER BY s.name, t.name;`, {}, 1000))));

server.registerTool('tars_sql_describe_table', {
  title: 'TARS SQL: describe a table',
  description: 'Columns, indexes, foreign keys and check constraints of one dbo table (e.g. SupportTickets, Projects, ProjectModules, ModuleDocChunks, VerificationRuns, Teams, TeamMembers).',
  inputSchema: { table: z.string().regex(/^[A-Za-z][A-Za-z0-9_]{0,127}$/, 'Plain table name in the dbo schema, e.g. SupportTickets') },
  annotations: READ,
}, guard(async ({ table }) => {
  const id = "OBJECT_ID(N'dbo.' + QUOTENAME(@t))";
  const r = await sql(`
    SELECT c.column_id AS Ordinal, c.name AS ColumnName, TYPE_NAME(c.user_type_id) AS DataType, c.max_length AS MaxLength,
           c.is_nullable AS Nullable, c.is_identity AS IsIdentity, dc.definition AS DefaultValue
    FROM sys.columns c LEFT JOIN sys.default_constraints dc ON dc.parent_object_id = c.object_id AND dc.parent_column_id = c.column_id
    WHERE c.object_id = ${id} ORDER BY c.column_id;
    SELECT i.name AS IndexName, i.is_primary_key AS IsPrimaryKey, i.is_unique AS IsUnique,
           STUFF((SELECT ', ' + c.name FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                  WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0
                  ORDER BY ic.key_ordinal FOR XML PATH('')), 1, 2, '') AS KeyColumns
    FROM sys.indexes i WHERE i.object_id = ${id} AND i.type > 0 ORDER BY i.index_id;
    SELECT fk.name AS ForeignKey, COL_NAME(fkc.parent_object_id, fkc.parent_column_id) AS ColumnName,
           OBJECT_NAME(fk.referenced_object_id) AS ReferencesTable, fk.delete_referential_action_desc AS OnDelete
    FROM sys.foreign_keys fk JOIN sys.foreign_key_columns fkc ON fkc.constraint_object_id = fk.object_id WHERE fk.parent_object_id = ${id};
    SELECT name AS CheckName, definition AS Definition FROM sys.check_constraints WHERE parent_object_id = ${id};`, { t: table });
  if (!r.resultSets[0] || r.resultSets[0].rowCount === 0) throw new Error(`Table dbo.${table} was not found.`);
  return asText(r);
}));

server.registerTool('tars_sql_query', {
  title: 'TARS SQL: run a read-only query',
  description: 'Runs T-SQL as the SELECT-only user tars_mcp_reader. Writes, DDL and EXEC are rejected by SQL Server permissions. Projects.TestPassword and SupportTickets.ReporterAuthTokenEnc are denied, so on those tables list columns instead of SELECT * and count with COUNT(ProjectId) / COUNT(TicketId) instead of COUNT(*). Credentials inside captured cURLs are masked in the output.',
  inputSchema: {
    sql: z.string().min(1).max(20000).describe('T-SQL to run; use SELECT or WITH.'),
    maxRows: z.number().int().min(1).max(1000).default(200).describe('Rows returned per result set (default 200, max 1000).'),
  },
  annotations: READ,
}, guard(async ({ sql: text, maxRows }) => asText(await sql(text, {}, maxRows))));

server.registerTool('tars_ticket', {
  title: 'TARS: ticket with its verification runs',
  description: 'One support ticket by code (e.g. SUP-1015): project, module, triage, status, BRD rule, explanation, captured request (credentials masked) and every Playwright verification run.',
  inputSchema: { ticketCode: z.string().regex(/^[A-Za-z]{2,10}-\d{1,9}$/, 'Ticket code such as SUP-1015') },
  annotations: READ,
}, guard(async ({ ticketCode }) => {
  const r = await sql(`
    SELECT t.TicketId, t.TicketCode, p.ProjectCode, p.ProjectName, t.ModuleName, t.RoutePath, t.PageUrl, t.ReporterEmail, t.ReporterRole,
           t.Description, t.TriageType, t.ActionType, t.Status, t.ViolatedBrdRule, t.UserExplanation, t.ReproPlanJson,
           t.CapturedCurl, t.ResponsePreview, t.DevFixNote, t.ReporterAuthTokenStorage, t.ReporterAuthTokenExpiresAt, t.CreatedAt, t.UpdatedAt
    FROM dbo.SupportTickets t JOIN dbo.Projects p ON p.ProjectId = t.ProjectId WHERE t.TicketCode = @code;
    SELECT r.RunId, r.RunType, r.Passed, r.Summary, r.ConsoleErrors, r.ApiCurl, r.ResponsePreview, r.ScreenshotPath, r.ExecutedAt
    FROM dbo.VerificationRuns r JOIN dbo.SupportTickets t ON t.TicketId = r.TicketId WHERE t.TicketCode = @code ORDER BY r.ExecutedAt;`, { code: ticketCode });
  if (!r.resultSets[0] || r.resultSets[0].rowCount === 0) throw new Error(`Ticket ${ticketCode} was not found.`);
  return asText(r);
}));

server.registerTool('tars_ticket_stats', {
  title: 'TARS: ticket counts',
  description: 'Ticket counts by status and by triage type, optionally for one project code.',
  inputSchema: { projectCode: z.string().regex(/^[A-Za-z0-9_-]{1,50}$/).optional().describe('Project code, e.g. HRMS. Omit for all projects.') },
  annotations: READ,
}, guard(async ({ projectCode }) => asText(await sql(`
  SELECT t.Status, COUNT(t.TicketId) AS Tickets FROM dbo.SupportTickets t JOIN dbo.Projects p ON p.ProjectId = t.ProjectId
  WHERE @pc = N'' OR p.ProjectCode = @pc GROUP BY t.Status ORDER BY Tickets DESC;
  SELECT ISNULL(t.TriageType, N'(not triaged)') AS TriageType, ISNULL(t.ActionType, N'-') AS ActionType, COUNT(t.TicketId) AS Tickets
  FROM dbo.SupportTickets t JOIN dbo.Projects p ON p.ProjectId = t.ProjectId
  WHERE @pc = N'' OR p.ProjectCode = @pc GROUP BY t.TriageType, t.ActionType ORDER BY Tickets DESC;`, { pc: projectCode ?? '' }))));

await server.connect(new StdioServerTransport());
console.error(`tars-sql MCP ready (${SERVER} / ${DATABASE}, read-only)`);
