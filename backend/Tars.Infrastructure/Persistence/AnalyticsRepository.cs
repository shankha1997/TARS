using System.Data;
using Dapper;
using Tars.Application.DTOs.Analytics;
using Tars.Application.Interfaces.Repositories;

namespace Tars.Infrastructure.Persistence;

public sealed class AnalyticsRepository(IDbConnectionFactory db) : IAnalyticsRepository
{
    public async Task<AnalyticsRawData> GetAsync(DateTime fromUtc, DateTime toUtc, DateTime prevFromUtc, int? projectId, bool hourly, int tzOffsetMinutes)
    {
        using var c = db.Create();
        using var multi = await c.QueryMultipleAsync(
            "dbo.usp_Analytics_Get",
            new { From = fromUtc, To = toUtc, PrevFrom = prevFromUtc, ProjectId = projectId, Hourly = hourly, TzOffsetMinutes = tzOffsetMinutes },
            commandType: CommandType.StoredProcedure);

        // Read order must match the result sets of dbo.usp_Analytics_Get.
        var periods = (await multi.ReadAsync<AnalyticsPeriodRow>()).ToList();
        var series = (await multi.ReadAsync<AnalyticsSeriesRow>()).ToList();
        var heatmap = (await multi.ReadAsync<AnalyticsHeatRow>()).ToList();
        var breakdowns = (await multi.ReadAsync<AnalyticsBreakdownRow>()).ToList();
        var byStatus = (await multi.ReadAsync<AnalyticsCountRow>()).ToList();
        var reasons = (await multi.ReadAsync<AnalyticsCountRow>()).ToList();
        var scoreBuckets = (await multi.ReadAsync<AnalyticsIndexCountRow>()).ToList();
        var byMode = (await multi.ReadAsync<AnalyticsModeRow>()).ToList();
        var bySource = (await multi.ReadAsync<AnalyticsSourceRow>()).ToList();
        var sessionLengths = (await multi.ReadAsync<AnalyticsSessionLengthRow>()).ToList();
        var knowledgeTotals = await multi.ReadSingleAsync<AnalyticsKnowledgeTotalsRow>();
        var knowledgeGroups = (await multi.ReadAsync<AnalyticsDimensionCountRow>()).ToList();
        var perProject = (await multi.ReadAsync<AnalyticsProjectKnowledgeRow>()).ToList();
        var recentErrors = (await multi.ReadAsync<AnalyticsErrorRow>()).ToList();

        return new AnalyticsRawData(periods, series, heatmap, breakdowns, byStatus, reasons, scoreBuckets, byMode, bySource,
            sessionLengths, knowledgeTotals, knowledgeGroups, perProject, recentErrors);
    }
}
