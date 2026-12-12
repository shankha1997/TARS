using Dapper;
using Tars.Api.Models;

namespace Tars.Api.Data;

public sealed class UsageRepository(IDbConnectionFactory db)
{
    public sealed record ModelWindowRow(
        string ModelId,
        int UsedTodayRequests,
        long UsedTodayTokens,
        int UsedLastMinuteRequests,
        long UsedLastMinuteTokens);

    public sealed record DailyAggRow(string Date, int Requests, long Tokens, int Errors, int AvgLatencyMs);
    public sealed record TotalsRow(int TotalRequests, long TotalTokens, int ErrorCount, int AvgLatencyMs);

    public async Task LogAsync(ApiUsageLog entry)
    {
        using var c = db.Create();
        await c.ExecuteAsync("""
            INSERT INTO dbo.ApiUsageLogs
                (ProjectId, SessionId, Operation, ModelId, PromptTokens, OutputTokens, TotalTokens, LatencyMs, Succeeded, HttpStatus, ErrorCode)
            VALUES
                (@ProjectId, @SessionId, @Operation, @ModelId, @PromptTokens, @OutputTokens, @TotalTokens, @LatencyMs, @Succeeded, @HttpStatus, @ErrorCode)
            """, entry);
    }

    public async Task<List<ModelWindowRow>> GetModelWindowsAsync(int? projectId = null)
    {
        using var c = db.Create();
        return (await c.QueryAsync<ModelWindowRow>("""
            DECLARE @todayStart DATETIME2 = DATEADD(DAY, DATEDIFF(DAY, 0, SYSUTCDATETIME()), 0);
            DECLARE @minuteAgo  DATETIME2 = DATEADD(MINUTE, -1, SYSUTCDATETIME());
            SELECT ModelId,
                   SUM(CASE WHEN CreatedAt >= @todayStart THEN 1 ELSE 0 END) AS UsedTodayRequests,
                   SUM(CASE WHEN CreatedAt >= @todayStart THEN CAST(TotalTokens AS BIGINT) ELSE 0 END) AS UsedTodayTokens,
                   SUM(CASE WHEN CreatedAt >= @minuteAgo  THEN 1 ELSE 0 END) AS UsedLastMinuteRequests,
                   SUM(CASE WHEN CreatedAt >= @minuteAgo  THEN CAST(TotalTokens AS BIGINT) ELSE 0 END) AS UsedLastMinuteTokens
            FROM dbo.ApiUsageLogs
            WHERE CreatedAt >= @todayStart
              AND (@projectId IS NULL OR ProjectId = @projectId)
            GROUP BY ModelId
            """, new { projectId })).ToList();
    }

    public async Task<TotalsRow> GetWindowTotalsAsync(int? projectId, int days)
    {
        var d = Math.Clamp(days, 1, 90);
        using var c = db.Create();
        return await c.QuerySingleAsync<TotalsRow>("""
            DECLARE @since DATETIME2 = DATEADD(DAY, -(@days - 1), DATEADD(DAY, DATEDIFF(DAY, 0, SYSUTCDATETIME()), 0));
            SELECT COUNT(*) AS TotalRequests,
                   ISNULL(SUM(CAST(TotalTokens AS BIGINT)), 0) AS TotalTokens,
                   ISNULL(SUM(CASE WHEN Succeeded = 0 THEN 1 ELSE 0 END), 0) AS ErrorCount,
                   ISNULL(AVG(CASE WHEN LatencyMs > 0 THEN LatencyMs ELSE NULL END), 0) AS AvgLatencyMs
            FROM dbo.ApiUsageLogs
            WHERE CreatedAt >= @since
              AND (@projectId IS NULL OR ProjectId = @projectId)
            """, new { projectId, days = d });
    }

    public async Task<List<DailyAggRow>> GetDailySeriesAsync(int? projectId, int days)
    {
        var d = Math.Clamp(days, 1, 90);
        using var c = db.Create();
        return (await c.QueryAsync<DailyAggRow>("""
            DECLARE @since DATETIME2 = DATEADD(DAY, -(@days - 1), DATEADD(DAY, DATEDIFF(DAY, 0, SYSUTCDATETIME()), 0));
            SELECT CONVERT(VARCHAR(10), CreatedAt, 23) AS [Date],
                   COUNT(*) AS Requests,
                   ISNULL(SUM(CAST(TotalTokens AS BIGINT)), 0) AS Tokens,
                   ISNULL(SUM(CASE WHEN Succeeded = 0 THEN 1 ELSE 0 END), 0) AS Errors,
                   ISNULL(AVG(CASE WHEN LatencyMs > 0 THEN LatencyMs ELSE NULL END), 0) AS AvgLatencyMs
            FROM dbo.ApiUsageLogs
            WHERE CreatedAt >= @since
              AND (@projectId IS NULL OR ProjectId = @projectId)
            GROUP BY CONVERT(VARCHAR(10), CreatedAt, 23)
            ORDER BY [Date] ASC
            """, new { projectId, days = d })).ToList();
    }

    public async Task<List<ProjectUsageRowDto>> GetByProjectAsync(int? projectId, int days)
    {
        var d = Math.Clamp(days, 1, 90);
        using var c = db.Create();
        return (await c.QueryAsync<ProjectUsageRowDto>("""
            DECLARE @since DATETIME2 = DATEADD(DAY, -(@days - 1), DATEADD(DAY, DATEDIFF(DAY, 0, SYSUTCDATETIME()), 0));
            SELECT l.ProjectId,
                   ISNULL(p.ProjectCode, N'SYSTEM') AS ProjectCode,
                   ISNULL(p.ProjectName, N'System / Indexing') AS ProjectName,
                   COUNT(*) AS Requests,
                   ISNULL(SUM(CAST(l.TotalTokens AS BIGINT)), 0) AS Tokens,
                   ISNULL(AVG(CASE WHEN l.LatencyMs > 0 THEN l.LatencyMs ELSE NULL END), 0) AS AvgLatencyMs
            FROM dbo.ApiUsageLogs l
            LEFT JOIN dbo.Projects p ON p.ProjectId = l.ProjectId
            WHERE l.CreatedAt >= @since
              AND (@projectId IS NULL OR l.ProjectId = @projectId)
            GROUP BY l.ProjectId, p.ProjectCode, p.ProjectName
            ORDER BY Tokens DESC, Requests DESC
            """, new { projectId, days = d })).ToList();
    }
}
