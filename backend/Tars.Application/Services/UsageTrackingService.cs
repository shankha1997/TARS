using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Tars.Application.DTOs.Usage;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;
using Tars.Domain.Catalog;
using Tars.Domain.Entities;

namespace Tars.Application.Services;

public sealed class UsageTrackingService(
    IUsageRepository repo,
    IAiSettingsService aiSettings,
    ILogger<UsageTrackingService> log) : IUsageTrackingService
{
    private static readonly ConcurrentDictionary<string, DateTimeOffset> Cooldowns = new(StringComparer.OrdinalIgnoreCase);

    public static void MarkRateLimited(string modelId, TimeSpan duration) =>
        Cooldowns[modelId] = DateTimeOffset.UtcNow + duration;

    public static void ClearCooldown(string modelId) =>
        Cooldowns.TryRemove(modelId, out _);

    public static int GetCooldownSecondsRemaining(string modelId)
    {
        if (!Cooldowns.TryGetValue(modelId, out var until)) return 0;
        var rem = (int)Math.Ceiling((until - DateTimeOffset.UtcNow).TotalSeconds);
        if (rem <= 0) { Cooldowns.TryRemove(modelId, out _); return 0; }
        return rem;
    }

    public static bool IsInCooldown(string modelId) => GetCooldownSecondsRemaining(modelId) > 0;

    public static (int PromptTokens, int OutputTokens, int TotalTokens) ExtractUsageMetadata(JsonNode? node)
    {
        var meta = node?["usageMetadata"];
        if (meta is null) return (0, 0, 0);
        var prompt = ReadInt(meta["promptTokenCount"]);
        var output = ReadInt(meta["candidatesTokenCount"]);
        var total = ReadInt(meta["totalTokenCount"]);
        if (total == 0 && (prompt > 0 || output > 0)) total = prompt + output;
        return (prompt, output, total);
    }

    public async Task RecordAsync(
        int? projectId,
        Guid? sessionId,
        string operation,
        string modelId,
        int promptTokens,
        int outputTokens,
        int totalTokens,
        int latencyMs,
        bool succeeded,
        int httpStatus = 200,
        string? errorCode = null)
    {
        try
        {
            if (totalTokens == 0 && (promptTokens > 0 || outputTokens > 0))
                totalTokens = promptTokens + outputTokens;

            await repo.LogAsync(new ApiUsageLog
            {
                ProjectId = projectId,
                SessionId = sessionId,
                Operation = operation,
                ModelId = string.IsNullOrWhiteSpace(modelId) ? "unknown" : modelId,
                PromptTokens = Math.Max(0, promptTokens),
                OutputTokens = Math.Max(0, outputTokens),
                TotalTokens = Math.Max(0, totalTokens),
                LatencyMs = Math.Max(0, latencyMs),
                Succeeded = succeeded,
                HttpStatus = httpStatus,
                ErrorCode = errorCode
            });
        }
        catch (Exception ex)
        {
            log.LogWarning("Could not persist API usage telemetry ({Msg})", ex.Message);
        }
    }

    public async Task<UsageSummaryDto> GetSummaryAsync(int? projectId = null, int days = 7, CancellationToken ct = default)
    {
        var cfg = await aiSettings.GetRuntimeAsync(ct);
        var windowsTask = repo.GetModelWindowsAsync(projectId);
        var totalsTask = repo.GetWindowTotalsAsync(projectId, days);
        var dailyTask = repo.GetDailySeriesAsync(projectId, days);
        var byProjectTask = repo.GetByProjectAsync(projectId, days);
        await Task.WhenAll(windowsTask, totalsTask, dailyTask, byProjectTask);

        var windowMap = windowsTask.Result.ToDictionary(w => w.ModelId, StringComparer.OrdinalIgnoreCase);
        var allModelIds = ModelCatalog.BuiltIn.Select(m => m.ModelId)
            .Concat(windowMap.Keys)
            .Append(cfg.DefaultModel)
            .Append(cfg.EmbeddingModel)
            .Where(m => !string.IsNullOrWhiteSpace(m) && !string.Equals(m, "mock", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var modelStatuses = new List<ModelQuotaStatusDto>(allModelIds.Count);
        foreach (var modelId in allModelIds)
        {
            var def = ModelCatalog.Find(modelId);
            var limits = ModelCatalog.LimitsFor(modelId, cfg.QuotaTier, cfg.CustomLimits);
            windowMap.TryGetValue(modelId, out var row);
            var usedTodayReq = row?.UsedTodayRequests ?? 0;
            var usedMinReq = row?.UsedLastMinuteRequests ?? 0;
            var usedTodayTok = row?.UsedTodayTokens ?? 0L;
            var usedMinTok = row?.UsedLastMinuteTokens ?? 0L;

            var remRpd = Math.Max(0, limits.Rpd - usedTodayReq);
            var remRpdPct = limits.Rpd <= 0 ? 100.0 : Math.Round(remRpd * 100.0 / limits.Rpd, 1);
            var remRpm = Math.Max(0, limits.Rpm - usedMinReq);
            var remTpm = Math.Max(0, (long)limits.Tpm - usedMinTok);
            var cooldown = GetCooldownSecondsRemaining(modelId);

            modelStatuses.Add(new ModelQuotaStatusDto(
                ModelId: modelId,
                DisplayName: def?.DisplayName ?? modelId,
                AnalysisMode: def?.RecommendedMode ?? AnalysisModes.Balanced,
                IsEmbedding: def?.IsEmbedding ?? modelId.Contains("embed", StringComparison.OrdinalIgnoreCase),
                UsedTodayRequests: usedTodayReq,
                LimitRpd: limits.Rpd,
                RemainingRpd: remRpd,
                RemainingRpdPercent: remRpdPct,
                UsedLastMinuteRequests: usedMinReq,
                LimitRpm: limits.Rpm,
                RemainingRpm: remRpm,
                UsedTodayTokens: usedTodayTok,
                UsedLastMinuteTokens: usedMinTok,
                LimitTpm: limits.Tpm,
                RemainingTpm: remTpm,
                IsRateLimited: cooldown > 0 || remRpm <= 0 || remRpd <= 0,
                CooldownSecondsRemaining: cooldown));
        }

        var totals = totalsTask.Result;
        var daily = dailyTask.Result.Select(r => new DailyUsagePointDto(r.Date, r.Requests, r.Tokens, r.Errors, r.AvgLatencyMs)).ToList();

        return new UsageSummaryDto(
            QuotaTier: cfg.QuotaTier,
            ActiveModel: cfg.DefaultModel,
            TotalRequests: totals.TotalRequests,
            TotalTokens: totals.TotalTokens,
            ErrorCount: totals.ErrorCount,
            AvgLatencyMs: totals.AvgLatencyMs,
            Models: modelStatuses,
            DailySeries: daily,
            ByProject: byProjectTask.Result);
    }

    private static int ReadInt(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<int>(out var i) ? i : 0;
}
