namespace Tars.Application.DTOs.Analytics;

// ---- Response contract (spec analytics-page.md) ----

public sealed record AnalyticsRangeDto(DateTimeOffset From, DateTimeOffset To, DateTimeOffset PreviousFrom, int Days, bool Hourly);

public sealed record AnalyticsTotalsDto(
    int Requests, long PromptTokens, long OutputTokens, long TotalTokens, int FailedRequests, double SuccessRate,
    int AvgLatencyMs, int P95LatencyMs, int Sessions, int Messages, int GroundedAnswers, int RefusedAnswers,
    double GroundedRate, double? AvgTopScore, int Uploads);

public sealed record AnalyticsOverviewDto(AnalyticsTotalsDto Current, AnalyticsTotalsDto Previous);

public sealed record AnalyticsSeriesPointDto(DateTimeOffset Bucket, int Requests, long PromptTokens, long OutputTokens, int Errors, int AvgLatencyMs);

public sealed record AnalyticsHeatCellDto(int Weekday, int Hour, int Requests);

public sealed record AnalyticsBreakdownDto(
    string Key, string Label, int Requests, long PromptTokens, long OutputTokens, long TotalTokens,
    int AvgLatencyMs, int P95LatencyMs, int Errors);

public sealed record AnalyticsCountDto(string Key, int Count);

public sealed record AnalyticsLabelCountDto(string Label, int Count);

public sealed record AnalyticsModeDto(string Key, int Count, long AvgTokens, int AvgLatencyMs);

public sealed record AnalyticsSourceDto(string Key, int Sessions, int Messages);

public sealed record AnalyticsChatDto(
    int Grounded, int Refused, IReadOnlyList<AnalyticsCountDto> Reasons, IReadOnlyList<AnalyticsLabelCountDto> ScoreBuckets,
    IReadOnlyList<AnalyticsModeDto> ByMode, IReadOnlyList<AnalyticsSourceDto> BySource,
    IReadOnlyList<AnalyticsLabelCountDto> SessionLengths, long AvgAnswerTokens, int AvgAnswerLatencyMs);

public sealed record AnalyticsProjectKnowledgeDto(string Key, string Label, int Documents, int Chunks, int Images);

public sealed record AnalyticsKnowledgeDto(
    int Uploads, IReadOnlyList<AnalyticsCountDto> ByStatus, long Pages, long OcrPages, long SkippedPages, long Chunks,
    IReadOnlyList<AnalyticsCountDto> ByEmbeddingMode, long TotalBytes, long AvgBytes,
    IReadOnlyList<AnalyticsProjectKnowledgeDto> PerProject);

public sealed record AnalyticsErrorDto(
    DateTimeOffset CreatedAt, string? ProjectCode, string Operation, string ModelId, int HttpStatus, string? ErrorCode, int LatencyMs);

public sealed record AnalyticsDto(
    AnalyticsRangeDto Range,
    AnalyticsOverviewDto Overview,
    IReadOnlyList<AnalyticsSeriesPointDto> Series,
    IReadOnlyList<AnalyticsHeatCellDto> Heatmap,
    IReadOnlyList<AnalyticsBreakdownDto> ByModel,
    IReadOnlyList<AnalyticsBreakdownDto> ByOperation,
    IReadOnlyList<AnalyticsBreakdownDto> ByProject,
    IReadOnlyList<AnalyticsCountDto> ByStatus,
    AnalyticsChatDto Chat,
    AnalyticsKnowledgeDto Knowledge,
    IReadOnlyList<AnalyticsErrorDto> RecentErrors);

// ---- Rows read by AnalyticsRepository (settable classes so Dapper converts Postgres int/bigint freely) ----

public sealed class AnalyticsPeriodRow
{
    public bool IsCurrent { get; set; }
    public int Requests { get; set; }
    public long PromptTokens { get; set; }
    public long OutputTokens { get; set; }
    public long TotalTokens { get; set; }
    public int FailedRequests { get; set; }
    public int AvgLatencyMs { get; set; }
    public int P95LatencyMs { get; set; }
    public int Sessions { get; set; }
    public int Messages { get; set; }
    public int GroundedAnswers { get; set; }
    public int RefusedAnswers { get; set; }
    public double? AvgTopScore { get; set; }
    public long AvgAnswerTokens { get; set; }
    public int AvgAnswerLatencyMs { get; set; }
    public int Uploads { get; set; }
}

public sealed class AnalyticsSeriesRow
{
    public DateTime Bucket { get; set; }
    public int Requests { get; set; }
    public long PromptTokens { get; set; }
    public long OutputTokens { get; set; }
    public int Errors { get; set; }
    public int AvgLatencyMs { get; set; }
}

public sealed class AnalyticsBreakdownRow
{
    public string Dimension { get; set; } = "";
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public int Requests { get; set; }
    public long PromptTokens { get; set; }
    public long OutputTokens { get; set; }
    public long TotalTokens { get; set; }
    public int AvgLatencyMs { get; set; }
    public int P95LatencyMs { get; set; }
    public int Errors { get; set; }
}

public sealed class AnalyticsDimensionCountRow
{
    public string Dimension { get; set; } = "";
    public string Key { get; set; } = "";
    public int Count { get; set; }
}

public sealed class AnalyticsIndexCountRow
{
    public int BucketIndex { get; set; }
    public int Count { get; set; }
}

public sealed class AnalyticsSessionLengthRow
{
    public int MessageCount { get; set; }
    public int Count { get; set; }
}

public sealed class AnalyticsKnowledgeTotalsRow
{
    public int Uploads { get; set; }
    public long Pages { get; set; }
    public long OcrPages { get; set; }
    public long SkippedPages { get; set; }
    public long Chunks { get; set; }
    public long TotalBytes { get; set; }
    public long AvgBytes { get; set; }
}

public sealed class AnalyticsErrorRow
{
    public DateTime CreatedAt { get; set; }
    public string? ProjectCode { get; set; }
    public string Operation { get; set; } = "";
    public string ModelId { get; set; } = "";
    public int HttpStatus { get; set; }
    public string? ErrorCode { get; set; }
    public int LatencyMs { get; set; }
}

public sealed class AnalyticsModeRow
{
    public string Key { get; set; } = "";
    public int Count { get; set; }
    public long AvgTokens { get; set; }
    public int AvgLatencyMs { get; set; }
}

public sealed class AnalyticsSourceRow
{
    public string Key { get; set; } = "";
    public int Sessions { get; set; }
    public int Messages { get; set; }
}

public sealed class AnalyticsCountRow
{
    public string Key { get; set; } = "";
    public int Count { get; set; }
}

public sealed class AnalyticsHeatRow
{
    public int Weekday { get; set; }
    public int Hour { get; set; }
    public int Requests { get; set; }
}

public sealed class AnalyticsProjectKnowledgeRow
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public int Documents { get; set; }
    public int Chunks { get; set; }
    public int Images { get; set; }
}

public sealed record AnalyticsRawData(
    IReadOnlyList<AnalyticsPeriodRow> Periods,
    IReadOnlyList<AnalyticsSeriesRow> Series,
    IReadOnlyList<AnalyticsHeatRow> Heatmap,
    IReadOnlyList<AnalyticsBreakdownRow> Breakdowns,
    IReadOnlyList<AnalyticsCountRow> ByStatus,
    IReadOnlyList<AnalyticsCountRow> Reasons,
    IReadOnlyList<AnalyticsIndexCountRow> ScoreBuckets,
    IReadOnlyList<AnalyticsModeRow> ByMode,
    IReadOnlyList<AnalyticsSourceRow> BySource,
    IReadOnlyList<AnalyticsSessionLengthRow> SessionLengths,
    AnalyticsKnowledgeTotalsRow KnowledgeTotals,
    IReadOnlyList<AnalyticsDimensionCountRow> KnowledgeGroups,
    IReadOnlyList<AnalyticsProjectKnowledgeRow> PerProject,
    IReadOnlyList<AnalyticsErrorRow> RecentErrors);
