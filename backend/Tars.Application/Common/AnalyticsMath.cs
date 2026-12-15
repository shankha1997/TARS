namespace Tars.Application.Common;

/// <summary>A reporting window in local time: [From, To) and the equally long period before it.</summary>
public sealed record AnalyticsWindow(DateTimeOffset From, DateTimeOffset To, DateTimeOffset PreviousFrom, int Days, bool Hourly)
{
    public TimeSpan Step => Hourly ? TimeSpan.FromHours(1) : TimeSpan.FromDays(1);
    public int BucketCount => Hourly ? 24 : Days;

    /// <summary>Start of every bucket in [From, To), oldest first.</summary>
    public IReadOnlyList<DateTimeOffset> Buckets() =>
        Enumerable.Range(0, BucketCount).Select(i => From + Step * i).ToList();
}

/// <summary>Pure range, bucket and distribution maths for GET /api/analytics (spec analytics-page.md).</summary>
public static class AnalyticsMath
{
    public static readonly int[] AllowedDays = [1, 7, 30, 90];

    public static readonly string[] SessionLengthLabels = ["1", "2", "3–4", "5–9", "10+"];

    public static bool IsAllowedDays(int days) => AllowedDays.Contains(days);

    /// <summary>
    /// days = 1 → the last 24 hours in hourly buckets ending at the end of the current hour;
    /// otherwise `days` whole local days ending at the end of today. `now` carries the local offset.
    /// shortcut: one UTC offset for the whole window (a DST change inside the window shifts buckets by an hour); use TimeZoneInfo per bucket if a DST zone ever hosts the API.
    /// </summary>
    public static AnalyticsWindow CreateWindow(int days, DateTimeOffset now)
    {
        if (!IsAllowedDays(days)) throw new ArgumentOutOfRangeException(nameof(days), days, "days must be 1, 7, 30 or 90.");
        var hourly = days == 1;
        var to = hourly
            ? new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, now.Offset).AddHours(1)
            : new DateTimeOffset(now.Date, now.Offset).AddDays(1);
        var length = hourly ? TimeSpan.FromHours(24) : TimeSpan.FromDays(days);
        var from = to - length;
        return new AnalyticsWindow(from, to, from - length, days, hourly);
    }

    /// <summary>One value per bucket: rows keyed by local bucket start, missing buckets from `empty`.</summary>
    public static List<T> ZeroFill<T>(AnalyticsWindow window, IReadOnlyDictionary<DateTime, T> rowsByLocalBucket, Func<DateTimeOffset, T> empty) =>
        window.Buckets().Select(b => rowsByLocalBucket.TryGetValue(b.DateTime, out var row) ? row : empty(b)).ToList();

    /// <summary>Raw FLOOR(score * 10) → bucket 0..9 (a score of exactly 1.0 belongs to the last bucket).</summary>
    public static int ScoreBucket(int rawIndex) => Math.Clamp(rawIndex, 0, 9);

    public static string ScoreBucketLabel(int bucket) => $"{bucket / 10.0:0.0}–{(bucket + 1) / 10.0:0.0}";

    /// <summary>Always 10 buckets "0.0–0.1" … "0.9–1.0".</summary>
    public static List<(string Label, int Count)> ScoreBuckets(IEnumerable<(int RawIndex, int Count)> rows)
    {
        var counts = new int[10];
        foreach (var (raw, count) in rows) counts[ScoreBucket(raw)] += count;
        return counts.Select((c, i) => (ScoreBucketLabel(i), c)).ToList();
    }

    public static string SessionLengthLabel(int messageCount) => messageCount switch
    {
        <= 1 => "1",
        2 => "2",
        <= 4 => "3–4",
        <= 9 => "5–9",
        _ => "10+"
    };

    /// <summary>Always the five labels "1", "2", "3–4", "5–9", "10+".</summary>
    public static List<(string Label, int Count)> SessionLengths(IEnumerable<(int MessageCount, int Count)> rows)
    {
        var counts = SessionLengthLabels.ToDictionary(l => l, _ => 0);
        foreach (var (messages, count) in rows) counts[SessionLengthLabel(messages)] += count;
        return SessionLengthLabels.Select(l => (l, counts[l])).ToList();
    }

    /// <summary>Percentage 0–100 with one decimal; `whenEmpty` when the denominator is 0.</summary>
    public static double Percent(int part, int whole, double whenEmpty) =>
        whole <= 0 ? whenEmpty : Math.Round(part * 100.0 / whole, 1);
}
