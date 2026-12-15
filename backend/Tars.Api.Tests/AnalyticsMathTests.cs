using Tars.Application.Common;
using Xunit;

namespace Tars.Api.Tests;

public class AnalyticsMathTests
{
    private static readonly TimeSpan Ist = TimeSpan.FromMinutes(330);
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 14, 37, 12, Ist);

    [Fact]
    public void Hourly_window_is_the_last_24_hours_ending_at_the_end_of_the_current_hour()
    {
        var w = AnalyticsMath.CreateWindow(1, Now);

        Assert.True(w.Hourly);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 15, 0, 0, Ist), w.To);
        Assert.Equal(new DateTimeOffset(2026, 12, 14, 15, 0, 0, Ist), w.From);
        Assert.Equal(new DateTimeOffset(2026, 12, 13, 15, 0, 0, Ist), w.PreviousFrom);
        var buckets = w.Buckets();
        Assert.Equal(24, buckets.Count);
        Assert.Equal(w.From, buckets[0]);
        Assert.Equal(w.To.AddHours(-1), buckets[^1]);
    }

    [Theory]
    [InlineData(7)]
    [InlineData(30)]
    [InlineData(90)]
    public void Daily_window_covers_whole_local_days_ending_tonight_and_previous_period_has_same_length(int days)
    {
        var w = AnalyticsMath.CreateWindow(days, Now);

        Assert.False(w.Hourly);
        Assert.Equal(new DateTimeOffset(2026, 12, 16, 0, 0, 0, Ist), w.To);
        Assert.Equal(w.To.AddDays(-days), w.From);
        Assert.Equal(w.From - w.PreviousFrom, w.To - w.From);
        var buckets = w.Buckets();
        Assert.Equal(days, buckets.Count);
        Assert.All(buckets, b => Assert.Equal(TimeSpan.Zero, b.TimeOfDay));
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 0, 0, 0, Ist), buckets[^1]);
    }

    [Fact]
    public void Window_at_exact_midnight_still_includes_today()
    {
        var w = AnalyticsMath.CreateWindow(7, new DateTimeOffset(2026, 12, 15, 0, 0, 0, Ist));
        Assert.Equal(new DateTimeOffset(2026, 12, 16, 0, 0, 0, Ist), w.To);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(14)]
    [InlineData(365)]
    public void Other_day_counts_are_rejected(int days)
    {
        Assert.False(AnalyticsMath.IsAllowedDays(days));
        Assert.Throws<ArgumentOutOfRangeException>(() => AnalyticsMath.CreateWindow(days, Now));
    }

    [Fact]
    public void ZeroFill_keeps_rows_and_fills_missing_buckets()
    {
        var w = AnalyticsMath.CreateWindow(7, Now);
        var rows = new Dictionary<DateTime, int> { [new DateTime(2026, 12, 15)] = 5, [new DateTime(2026, 12, 9)] = 2 };

        var filled = AnalyticsMath.ZeroFill(w, rows, _ => 0);

        Assert.Equal([2, 0, 0, 0, 0, 0, 5], filled);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(5, 5)]
    [InlineData(9, 9)]
    [InlineData(10, 9)] // FLOOR(1.0 * 10) = 10 → last bucket
    public void Score_bucket_is_clamped(int raw, int expected) =>
        Assert.Equal(expected, AnalyticsMath.ScoreBucket(raw));

    [Fact]
    public void Score_buckets_are_always_ten_with_labels()
    {
        var b = AnalyticsMath.ScoreBuckets([(10, 2), (9, 1), (3, 4)]);

        Assert.Equal(10, b.Count);
        Assert.Equal("0.0–0.1", b[0].Label);
        Assert.Equal("0.9–1.0", b[9].Label);
        Assert.Equal(3, b[9].Count);
        Assert.Equal(4, b[3].Count);
        Assert.Equal(7, b.Sum(x => x.Count));
    }

    [Fact]
    public void Session_lengths_use_five_fixed_labels()
    {
        var s = AnalyticsMath.SessionLengths([(0, 1), (1, 1), (2, 3), (4, 2), (6, 1), (10, 5), (40, 1)]);

        Assert.Equal(["1", "2", "3–4", "5–9", "10+"], s.Select(x => x.Label));
        Assert.Equal([2, 3, 2, 1, 6], s.Select(x => x.Count));
    }

    [Fact]
    public void Percent_uses_fallback_when_empty()
    {
        Assert.Equal(100, AnalyticsMath.Percent(0, 0, 100));
        Assert.Equal(0, AnalyticsMath.Percent(0, 0, 0));
        Assert.Equal(54.8, AnalyticsMath.Percent(40, 73, 100));
    }
}
