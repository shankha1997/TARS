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
    IVectorStoreService vectorStore,
    INarrationService narration) : ApiControllerBase
{
    [HttpGet("summary")]
    public async Task<ActionResult<DashboardSummaryDto>> Summary(CancellationToken ct)
    {
        var countsTask = dashboard.GetCountsAsync();
        var aiTask = aiSettings.GetRuntimeAsync(ct);
        var usageTask = usage.GetSummaryAsync(null, 1, ct);

        var vectorTask = vectorStore.IsEnabled
            ? vectorStore.GetReadOnlyStatusAsync(ct)
            : Task.FromResult<(bool Connected, bool ExtensionEnabled, long RowCount, string? ErrorCategory, string? Message)>(
                (false, false, 0, "Disabled", "Supabase pgvector search disabled."));

        var voiceTask = narration.IsEnabledAsync(ct);
        await Task.WhenAll(countsTask, aiTask, usageTask, vectorTask, voiceTask);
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
                Provider: "Supabase pgvector",
                Enabled: vectorStore.IsEnabled,
                HasToken: vectorStore.IsConfigured,
                Connected: v.Connected && v.ExtensionEnabled,
                PointCount: v.RowCount,
                Endpoint: vectorStore.EndpointHost,
                CollectionName: "public.module_doc_chunks",
                CollectionExists: v.ExtensionEnabled,
                ErrorCategory: v.ErrorCategory,
                StatusMessage: v.Message),
            Ai: new DashboardAiStatusDto(ai.HasApiKey, ai.IsValidated, ai.IsMock, ai.DefaultModel, ai.DefaultAnalysisMode, ai.QuotaTier, voiceTask.Result),
            TodayUsage: new DashboardTodayUsageDto(
                Requests: todayRequests,
                Tokens: todayTokens,
                ActiveModelRemainingRpd: activeQuota?.RemainingRpd ?? 0,
                ActiveModelLimitRpd: activeQuota?.LimitRpd ?? 0,
                ActiveModelRemainingPercent: activeQuota?.RemainingRpdPercent ?? 100)));
    }
}
