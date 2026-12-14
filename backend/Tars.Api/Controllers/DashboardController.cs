using Microsoft.AspNetCore.Mvc;
using Tars.Application.DTOs.Dashboard;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;

namespace Tars.Api.Controllers;

[Route("api/dashboard")]
public sealed class DashboardController(
    IDashboardRepository dashboard,
    IAiSettingsService aiSettings,
    IUsageTrackingService usage,
    IQdrantVectorService qdrant) : ApiControllerBase
{
    [HttpGet("summary")]
    public async Task<ActionResult<DashboardSummaryDto>> Summary(CancellationToken ct)
    {
        var countsTask = dashboard.GetCountsAsync();
        var aiTask = aiSettings.GetRuntimeAsync(ct);
        var usageTask = usage.GetSummaryAsync(null, 1, ct);
        await qdrant.EnsureLoadedAsync(ct);
        var qCfg = qdrant.CurrentSettings();

        var vectorTask = qCfg.Enabled
            ? qdrant.GetReadOnlyStatusAsync(ct)
            : Task.FromResult<(bool Connected, bool CollectionExists, long RowCount, string? ErrorCategory, string? Message)>(
                (false, false, 0, "Disabled", "Qdrant vector search disabled."));

        await Task.WhenAll(countsTask, aiTask, usageTask, vectorTask);
        var c = countsTask.Result;
        var ai = aiTask.Result;
        var u = usageTask.Result;
        var v = vectorTask.Result;

        var activeQuota = u.Models.FirstOrDefault(m => string.Equals(m.ModelId, ai.DefaultModel, StringComparison.OrdinalIgnoreCase))
            ?? u.Models.FirstOrDefault();

        var todayRequests = u.Models.Sum(m => m.UsedTodayRequests);
        var todayTokens = u.Models.Sum(m => m.UsedTodayTokens);

        return Ok(new DashboardSummaryDto(
            Projects: c.Projects,
            ActiveProjects: c.ActiveProjects,
            Documents: c.Documents,
            Chunks: c.Chunks,
            Images: c.Images,
            ChatSessions: c.ChatSessions,
            ChatMessages: c.ChatMessages,
            VectorStore: new DashboardVectorStatusDto(
                Provider: "Qdrant",
                Enabled: qCfg.Enabled,
                HasToken: qCfg.HasToken,
                Connected: v.Connected,
                PointCount: v.RowCount,
                Endpoint: qCfg.Endpoint,
                CollectionName: qCfg.CollectionName,
                CollectionExists: v.CollectionExists,
                ErrorCategory: v.ErrorCategory,
                StatusMessage: v.Message),
            Ai: new DashboardAiStatusDto(ai.HasApiKey, ai.IsValidated, ai.IsMock, ai.DefaultModel, ai.DefaultAnalysisMode, ai.QuotaTier),
            TodayUsage: new DashboardTodayUsageDto(
                Requests: todayRequests,
                Tokens: todayTokens,
                ActiveModelRemainingRpd: activeQuota?.RemainingRpd ?? 0,
                ActiveModelLimitRpd: activeQuota?.LimitRpd ?? 0,
                ActiveModelRemainingPercent: activeQuota?.RemainingRpdPercent ?? 100)));
    }
}
