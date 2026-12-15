using Dapper;
using Tars.Application.DTOs.Usage;
using Tars.Application.Interfaces.Repositories;
using Tars.Domain.Entities;

namespace Tars.Infrastructure.Persistence;

public sealed class UsageRepository(IDbConnectionFactory db) : IUsageRepository
{
    public async Task LogAsync(ApiUsageLog entry)
    {
        const string sql = """
            INSERT INTO public.api_usage_logs
                (project_id, session_id, operation, model_id, prompt_tokens, output_tokens, total_tokens, latency_ms, succeeded, http_status, error_code)
            VALUES
                (@ProjectId, @SessionId, @Operation, @ModelId, @PromptTokens, @OutputTokens, @TotalTokens, @LatencyMs, @Succeeded, @HttpStatus, @ErrorCode);
            """;

        using var c = await db.OpenAsync();
        await c.ExecuteAsync(sql, new
        {
            entry.ProjectId,
            entry.SessionId,
            entry.Operation,
            entry.ModelId,
            entry.PromptTokens,
            entry.OutputTokens,
            entry.TotalTokens,
            entry.LatencyMs,
            entry.Succeeded,
            entry.HttpStatus,
            entry.ErrorCode
        });
    }

    public async Task<List<UsageModelWindowRow>> GetModelWindowsAsync(int? projectId = null)
    {
        const string sql = """
            WITH bounds AS (
                SELECT date_trunc('day', now() AT TIME ZONE 'UTC') AT TIME ZONE 'UTC' AS today_start,
                       now() - interval '1 minute' AS minute_ago
            )
            SELECT l.model_id AS "ModelId",
                   SUM(CASE WHEN l.created_at >= b.today_start THEN 1 ELSE 0 END)::int AS "UsedTodayRequests",
                   SUM(CASE WHEN l.created_at >= b.today_start THEN l.total_tokens::bigint ELSE 0 END)::bigint AS "UsedTodayTokens",
                   SUM(CASE WHEN l.created_at >= b.minute_ago  THEN 1 ELSE 0 END)::int AS "UsedLastMinuteRequests",
                   SUM(CASE WHEN l.created_at >= b.minute_ago  THEN l.total_tokens::bigint ELSE 0 END)::bigint AS "UsedLastMinuteTokens"
            FROM public.api_usage_logs l
            CROSS JOIN bounds b
            WHERE l.created_at >= b.today_start
              AND (@ProjectId::int IS NULL OR l.project_id = @ProjectId)
            GROUP BY l.model_id;
            """;

        using var c = await db.OpenAsync();
        return (await c.QueryAsync<UsageModelWindowRow>(sql, new { ProjectId = projectId })).ToList();
    }

    public async Task<UsageTotalsRow> GetWindowTotalsAsync(int? projectId, int days)
    {
        var d = Math.Clamp(days, 1, 90);
        const string sql = """
            WITH bounds AS (
                SELECT (date_trunc('day', now() AT TIME ZONE 'UTC') - make_interval(days => @Days - 1)) AT TIME ZONE 'UTC' AS since_utc
            )
            SELECT COUNT(*)::int AS "TotalRequests",
                   COALESCE(SUM(l.total_tokens::bigint), 0)::bigint AS "TotalTokens",
                   COALESCE(SUM(CASE WHEN l.succeeded = false THEN 1 ELSE 0 END), 0)::int AS "ErrorCount",
                   COALESCE(AVG(NULLIF(l.latency_ms, 0)), 0)::int AS "AvgLatencyMs"
            FROM public.api_usage_logs l
            CROSS JOIN bounds b
            WHERE l.created_at >= b.since_utc
              AND (@ProjectId::int IS NULL OR l.project_id = @ProjectId);
            """;

        using var c = await db.OpenAsync();
        return await c.QuerySingleAsync<UsageTotalsRow>(sql, new { ProjectId = projectId, Days = d });
    }

    public async Task<List<UsageDailyAggRow>> GetDailySeriesAsync(int? projectId, int days)
    {
        var d = Math.Clamp(days, 1, 90);
        const string sql = """
            WITH bounds AS (
                SELECT (date_trunc('day', now() AT TIME ZONE 'UTC') - make_interval(days => @Days - 1)) AT TIME ZONE 'UTC' AS since_utc
            )
            SELECT to_char(l.created_at AT TIME ZONE 'UTC', 'YYYY-MM-DD') AS "Date",
                   COUNT(*)::int AS "Requests",
                   COALESCE(SUM(l.total_tokens::bigint), 0)::bigint AS "Tokens",
                   COALESCE(SUM(CASE WHEN l.succeeded = false THEN 1 ELSE 0 END), 0)::int AS "Errors",
                   COALESCE(AVG(NULLIF(l.latency_ms, 0)), 0)::int AS "AvgLatencyMs"
            FROM public.api_usage_logs l
            CROSS JOIN bounds b
            WHERE l.created_at >= b.since_utc
              AND (@ProjectId::int IS NULL OR l.project_id = @ProjectId)
            GROUP BY to_char(l.created_at AT TIME ZONE 'UTC', 'YYYY-MM-DD')
            ORDER BY "Date" ASC;
            """;

        using var c = await db.OpenAsync();
        return (await c.QueryAsync<UsageDailyAggRow>(sql, new { ProjectId = projectId, Days = d })).ToList();
    }

    public async Task<List<ProjectUsageRowDto>> GetByProjectAsync(int? projectId, int days)
    {
        var d = Math.Clamp(days, 1, 90);
        const string sql = """
            WITH bounds AS (
                SELECT (date_trunc('day', now() AT TIME ZONE 'UTC') - make_interval(days => @Days - 1)) AT TIME ZONE 'UTC' AS since_utc
            )
            SELECT l.project_id AS "ProjectId",
                   COALESCE(p.project_code, 'SYSTEM') AS "ProjectCode",
                   COALESCE(p.project_name, 'System / Indexing') AS "ProjectName",
                   COUNT(*)::int AS "Requests",
                   COALESCE(SUM(l.total_tokens::bigint), 0)::bigint AS "Tokens",
                   COALESCE(AVG(NULLIF(l.latency_ms, 0)), 0)::int AS "AvgLatencyMs"
            FROM public.api_usage_logs l
            CROSS JOIN bounds b
            LEFT JOIN public.projects p ON p.project_id = l.project_id
            WHERE l.created_at >= b.since_utc
              AND (@ProjectId::int IS NULL OR l.project_id = @ProjectId)
            GROUP BY l.project_id, p.project_code, p.project_name
            ORDER BY "Tokens" DESC, "Requests" DESC;
            """;

        using var c = await db.OpenAsync();
        return (await c.QueryAsync<ProjectUsageRowDto>(sql, new { ProjectId = projectId, Days = d })).ToList();
    }
}
