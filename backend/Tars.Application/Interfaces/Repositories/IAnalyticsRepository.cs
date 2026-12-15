using Tars.Application.DTOs.Analytics;

namespace Tars.Application.Interfaces.Repositories;

public interface IAnalyticsRepository
{
    /// <summary>All analytics result sets for [fromUtc, toUtc) and [prevFromUtc, fromUtc); buckets shifted by tzOffsetMinutes.</summary>
    Task<AnalyticsRawData> GetAsync(DateTime fromUtc, DateTime toUtc, DateTime prevFromUtc, int? projectId, bool hourly, int tzOffsetMinutes);
}
