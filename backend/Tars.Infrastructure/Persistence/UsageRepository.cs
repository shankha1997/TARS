using System.Data;
using Dapper;
using Tars.Application.DTOs.Usage;
using Tars.Application.Interfaces.Repositories;
using Tars.Domain.Entities;

namespace Tars.Infrastructure.Persistence;

public sealed class UsageRepository(IDbConnectionFactory db) : IUsageRepository
{
    public async Task LogAsync(ApiUsageLog entry)
    {
        using var c = db.Create();
        await c.ExecuteAsync(
            "dbo.usp_Usage_Log",
            new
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
            },
            commandType: CommandType.StoredProcedure);
    }

    public async Task<List<UsageModelWindowRow>> GetModelWindowsAsync(int? projectId = null)
    {
        using var c = db.Create();
        return (await c.QueryAsync<UsageModelWindowRow>(
            "dbo.usp_Usage_GetModelWindows",
            new { ProjectId = projectId },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public async Task<UsageTotalsRow> GetWindowTotalsAsync(int? projectId, int days)
    {
        var d = Math.Clamp(days, 1, 90);
        using var c = db.Create();
        return await c.QuerySingleAsync<UsageTotalsRow>(
            "dbo.usp_Usage_GetWindowTotals",
            new { ProjectId = projectId, Days = d },
            commandType: CommandType.StoredProcedure);
    }

    public async Task<List<UsageDailyAggRow>> GetDailySeriesAsync(int? projectId, int days)
    {
        var d = Math.Clamp(days, 1, 90);
        using var c = db.Create();
        return (await c.QueryAsync<UsageDailyAggRow>(
            "dbo.usp_Usage_GetDailySeries",
            new { ProjectId = projectId, Days = d },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public async Task<List<ProjectUsageRowDto>> GetByProjectAsync(int? projectId, int days)
    {
        var d = Math.Clamp(days, 1, 90);
        using var c = db.Create();
        return (await c.QueryAsync<ProjectUsageRowDto>(
            "dbo.usp_Usage_GetByProject",
            new { ProjectId = projectId, Days = d },
            commandType: CommandType.StoredProcedure)).ToList();
    }
}
