<#
.SYNOPSIS
  Runs one read-only SQL request against TARS's development database for the MCP server.

.DESCRIPTION
  Development only. Request JSON on stdin: { "sql": "...", "params": { "name": "value" }, "maxRows": 200 }
  Response JSON on stdout:                 { "ok": true, "server", "database", "resultSets": [...] } or { "ok": false, "error": "..." }

  Safety, in order:
    1. -Server must be local (localhost, ., (local), 127.0.0.1, optional \Instance) and is reached over
       SHARED MEMORY ("lpc:"), which can only connect to this machine.
    2. -Database must be TarsChatbotStudioDb (TARS's database) and contain TARS's core tables.
    3. The SQL runs as the login-less database user tars_mcp_reader (database\mcp-reader.sql) after
       EXECUTE AS USER ... WITH NO REVERT. It holds SELECT only, so writes, DDL and EXEC fail inside
       SQL Server, and it is denied the secret columns (AiProviderSettings.ApiKeyEnc, Projects.ProjectApiKeyEnc, Projects.ProjectApiKeyHash).
    4. Windows authentication only; no passwords. Pooling is off so an impersonated session is never reused.
#>
[CmdletBinding()]
param(
    [string]$Server = 'localhost\SQLEXPRESS',
    [string]$Database = 'TarsChatbotStudioDb'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Web.Extensions
$serializer = New-Object System.Web.Script.Serialization.JavaScriptSerializer
$serializer.MaxJsonLength = [int]::MaxValue
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Write-Response($obj) {
    $bytes = $utf8.GetBytes((ConvertTo-Json -InputObject $obj -Depth 8 -Compress))
    $out = [Console]::OpenStandardOutput()
    $out.Write($bytes, 0, $bytes.Length)
    $out.Flush()
}
function Stop-WithError($message) { Write-Response @{ ok = $false; error = [string]$message }; exit 0 }

function Convert-Value($v) {
    if ($v -is [DBNull]) { return $null }
    if ($v -is [datetime]) { return $v.ToString('yyyy-MM-ddTHH:mm:ss.fffffff') }
    if ($v -is [DateTimeOffset]) { return $v.ToString('o') }
    if ($v -is [byte[]]) { $h = [BitConverter]::ToString($v).Replace('-', ''); if ($h.Length -gt 128) { $h = $h.Substring(0, 128) + '...' }; return '0x' + $h }
    if ($v -is [string]) { if ($v.Length -gt 4000) { return $v.Substring(0, 4000) + '...[truncated]' }; return $v }
    if ($v -is [guid] -or $v -is [timespan]) { return $v.ToString() }
    return $v
}

if ($Server -notmatch '^(localhost|\.|\(local\)|127\.0\.0\.1)(\\[A-Za-z][A-Za-z0-9_]{0,63})?$') { Stop-WithError "Refusing server '$Server': only a local development instance is allowed." }
if ($Database -ne 'TarsChatbotStudioDb') { Stop-WithError "Refusing database '$Database': this server only reads TARS's database TarsChatbotStudioDb." }

try {
    $reader0 = New-Object System.IO.StreamReader([Console]::OpenStandardInput(), $utf8)
    $request = $serializer.DeserializeObject($reader0.ReadToEnd())
} catch { Stop-WithError "Bad request JSON: $($_.Exception.Message)" }
$sql = [string]$request['sql']
if (-not $sql.Trim()) { Stop-WithError 'Empty sql.' }
$maxRows = 200
if ($request.ContainsKey('maxRows')) { $maxRows = [Math]::Min([Math]::Max([int]$request['maxRows'], 1), 1000) }

$dataSource = 'lpc:' + ($Server -replace '^127\.0\.0\.1', 'localhost')
$connectionString = "Data Source=$dataSource;Initial Catalog=$Database;Integrated Security=SSPI;Pooling=false;Connect Timeout=10;Application Name=tars-sql-mcp"
$connection = New-Object System.Data.SqlClient.SqlConnection $connectionString
$clock = [Diagnostics.Stopwatch]::StartNew()
try {
    $connection.Open()

    $c = $connection.CreateCommand(); $c.CommandTimeout = 10
    $c.CommandText = "SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID('dbo') AND name IN (N'Projects', N'ProjectModules', N'AiProviderSettings', N'ChatSessions')"
    if ([int]$c.ExecuteScalar() -ne 4) { Stop-WithError "Database '$Database' does not look like TARS's (core tables missing). Run database\schema.sql first." }

    $c.CommandText = "SELECT COUNT(*) FROM sys.database_principals WHERE name = N'tars_mcp_reader' AND type = 'S'"
    if ([int]$c.ExecuteScalar() -ne 1) { Stop-WithError "The read-only user tars_mcp_reader does not exist yet. Run once: sqlcmd -S `"$Server`" -E -C -b -i database\mcp-reader.sql" }

    $c.CommandText = "EXECUTE AS USER = N'tars_mcp_reader' WITH NO REVERT"
    [void]$c.ExecuteNonQuery()

    $cmd = $connection.CreateCommand(); $cmd.CommandTimeout = 15; $cmd.CommandText = $sql
    if ($request.ContainsKey('params') -and $request['params']) {
        foreach ($name in $request['params'].Keys) {
            if ($name -notmatch '^[A-Za-z][A-Za-z0-9_]{0,63}$') { Stop-WithError "Bad parameter name '$name'." }
            $p = $cmd.Parameters.Add("@$name", [System.Data.SqlDbType]::NVarChar, 4000)
            $p.Value = [string]$request['params'][$name]
        }
    }

    $resultSets = New-Object System.Collections.ArrayList
    $reader = $cmd.ExecuteReader()
    do {
        $cols = New-Object System.Collections.ArrayList
        for ($i = 0; $i -lt $reader.FieldCount; $i++) { [void]$cols.Add(@{ name = $reader.GetName($i); type = $reader.GetDataTypeName($i) }) }
        $rows = New-Object System.Collections.ArrayList
        $total = 0
        while ($reader.Read()) {
            $total++
            if ($rows.Count -lt $maxRows) {
                $vals = New-Object object[] $reader.FieldCount
                [void]$reader.GetValues($vals)
                $row = New-Object System.Collections.ArrayList
                foreach ($v in $vals) { [void]$row.Add((Convert-Value $v)) }
                [void]$rows.Add($row)
            }
        }
        if ($cols.Count -gt 0 -and $resultSets.Count -lt 5) {
            [void]$resultSets.Add(@{ columns = $cols; rows = $rows; rowCount = $total; truncated = ($total -gt $maxRows) })
        }
    } while ($reader.NextResult())
    $reader.Close()

    Write-Response @{ ok = $true; server = $Server; database = $Database; elapsedMs = $clock.ElapsedMilliseconds; resultSets = $resultSets }
} catch {
    $inner = $_.Exception
    while ($inner.InnerException) { $inner = $inner.InnerException }
    Stop-WithError $inner.Message
} finally {
    $connection.Dispose()
}
