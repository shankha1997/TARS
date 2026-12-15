using Tars.Application.Common;
using Tars.Application.DTOs.Analytics;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;

namespace Tars.Application.Services;

public sealed class AnalyticsService(IAnalyticsRepository repo) : IAnalyticsService
{
    public async Task<AnalyticsDto> GetAsync(int days, int? projectId, CancellationToken ct = default)
    {
        // Buckets follow the server's local clock (spec analytics-page.md §11).
        var window = AnalyticsMath.CreateWindow(days, DateTimeOffset.Now);
        var raw = await repo.GetAsync(
            window.From.UtcDateTime, window.To.UtcDateTime, window.PreviousFrom.UtcDateTime,
            projectId, window.Hourly, (int)window.From.Offset.TotalMinutes);

        var current = raw.Periods.FirstOrDefault(p => p.IsCurrent) ?? new AnalyticsPeriodRow { IsCurrent = true };
        var previous = raw.Periods.FirstOrDefault(p => !p.IsCurrent) ?? new AnalyticsPeriodRow();

        var seriesByBucket = raw.Series.ToDictionary(
            r => r.Bucket,
            r => new AnalyticsSeriesPointDto(new DateTimeOffset(r.Bucket, window.From.Offset), r.Requests, r.PromptTokens, r.OutputTokens, r.Errors, r.AvgLatencyMs));
        var series = AnalyticsMath.ZeroFill(window, seriesByBucket, b => new AnalyticsSeriesPointDto(b, 0, 0, 0, 0, 0));

        List<AnalyticsBreakdownDto> Breakdown(string dimension) => raw.Breakdowns
            .Where(r => r.Dimension == dimension)
            .OrderByDescending(r => r.Requests)
            .Select(r => new AnalyticsBreakdownDto(r.Key, r.Label, r.Requests, r.PromptTokens, r.OutputTokens, r.TotalTokens, r.AvgLatencyMs, r.P95LatencyMs, r.Errors))
            .ToList();

        List<AnalyticsCountDto> Group(string dimension) => raw.KnowledgeGroups
            .Where(r => r.Dimension == dimension)
            .Select(r => new AnalyticsCountDto(r.Key, r.Count))
            .ToList();

        var chat = new AnalyticsChatDto(
            Grounded: current.GroundedAnswers,
            Refused: current.RefusedAnswers,
            Reasons: raw.Reasons.Select(r => new AnalyticsCountDto(r.Key, r.Count)).ToList(),
            ScoreBuckets: AnalyticsMath.ScoreBuckets(raw.ScoreBuckets.Select(r => (r.BucketIndex, r.Count)))
                .Select(b => new AnalyticsLabelCountDto(b.Label, b.Count)).ToList(),
            ByMode: raw.ByMode.Select(r => new AnalyticsModeDto(r.Key, r.Count, r.AvgTokens, r.AvgLatencyMs)).ToList(),
            BySource: raw.BySource.Select(r => new AnalyticsSourceDto(r.Key, r.Sessions, r.Messages)).ToList(),
            SessionLengths: AnalyticsMath.SessionLengths(raw.SessionLengths.Select(r => (r.MessageCount, r.Count)))
                .Select(b => new AnalyticsLabelCountDto(b.Label, b.Count)).ToList(),
            AvgAnswerTokens: current.AvgAnswerTokens,
            AvgAnswerLatencyMs: current.AvgAnswerLatencyMs);

        var k = raw.KnowledgeTotals;
        var knowledge = new AnalyticsKnowledgeDto(
            k.Uploads, Group("status"), k.Pages, k.OcrPages, k.SkippedPages, k.Chunks, Group("embedding"), k.TotalBytes, k.AvgBytes,
            raw.PerProject.Select(r => new AnalyticsProjectKnowledgeDto(r.Key, r.Label, r.Documents, r.Chunks, r.Images)).ToList());

        return new AnalyticsDto(
            Range: new AnalyticsRangeDto(window.From, window.To, window.PreviousFrom, window.Days, window.Hourly),
            Overview: new AnalyticsOverviewDto(ToTotals(current), ToTotals(previous)),
            Series: series,
            Heatmap: raw.Heatmap.Where(h => h.Requests > 0).Select(h => new AnalyticsHeatCellDto(h.Weekday, h.Hour, h.Requests)).ToList(),
            ByModel: Breakdown("model"),
            ByOperation: Breakdown("operation"),
            ByProject: Breakdown("project"),
            ByStatus: raw.ByStatus.Select(r => new AnalyticsCountDto(r.Key, r.Count)).ToList(),
            Chat: chat,
            Knowledge: knowledge,
            RecentErrors: raw.RecentErrors.Select(e => new AnalyticsErrorDto(
                new DateTimeOffset(DateTime.SpecifyKind(e.CreatedAt, DateTimeKind.Utc)),
                e.ProjectCode, e.Operation, e.ModelId, e.HttpStatus, e.ErrorCode, e.LatencyMs)).ToList());
    }

    private static AnalyticsTotalsDto ToTotals(AnalyticsPeriodRow p) => new(
        Requests: p.Requests,
        PromptTokens: p.PromptTokens,
        OutputTokens: p.OutputTokens,
        TotalTokens: p.TotalTokens,
        FailedRequests: p.FailedRequests,
        SuccessRate: AnalyticsMath.Percent(p.Requests - p.FailedRequests, p.Requests, whenEmpty: 100),
        AvgLatencyMs: p.AvgLatencyMs,
        P95LatencyMs: p.P95LatencyMs,
        Sessions: p.Sessions,
        Messages: p.Messages,
        GroundedAnswers: p.GroundedAnswers,
        RefusedAnswers: p.RefusedAnswers,
        GroundedRate: AnalyticsMath.Percent(p.GroundedAnswers, p.GroundedAnswers + p.RefusedAnswers, whenEmpty: 0),
        AvgTopScore: p.AvgTopScore is { } s ? Math.Round(s, 3) : null,
        Uploads: p.Uploads);
}
