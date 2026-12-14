namespace Tars.Application.DTOs.Usage;

public sealed record ModelQuotaStatusDto(
    string ModelId,
    string DisplayName,
    string AnalysisMode,
    bool IsEmbedding,
    int UsedTodayRequests,
    int LimitRpd,
    int RemainingRpd,
    double RemainingRpdPercent,
    int UsedLastMinuteRequests,
    int LimitRpm,
    int RemainingRpm,
    long UsedTodayTokens,
    long UsedLastMinuteTokens,
    int LimitTpm,
    long RemainingTpm,
    bool IsRateLimited,
    int CooldownSecondsRemaining);

public sealed record DailyUsagePointDto(string Date, int Requests, long Tokens, int Errors, int AvgLatencyMs);

public sealed record ProjectUsageRowDto(int? ProjectId, string ProjectCode, string ProjectName, int Requests, long Tokens, int AvgLatencyMs);

public sealed record UsageSummaryDto(
    string QuotaTier,
    string ActiveModel,
    int TotalRequests,
    long TotalTokens,
    int ErrorCount,
    int AvgLatencyMs,
    IReadOnlyList<ModelQuotaStatusDto> Models,
    IReadOnlyList<DailyUsagePointDto> DailySeries,
    IReadOnlyList<ProjectUsageRowDto> ByProject);

public sealed record UsageModelWindowRow(
    string ModelId,
    int UsedTodayRequests,
    long UsedTodayTokens,
    int UsedLastMinuteRequests,
    long UsedLastMinuteTokens);

public sealed record UsageDailyAggRow(string Date, int Requests, long Tokens, int Errors, int AvgLatencyMs);

public sealed record UsageTotalsRow(int TotalRequests, long TotalTokens, int ErrorCount, int AvgLatencyMs);
