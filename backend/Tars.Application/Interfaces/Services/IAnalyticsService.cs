using Tars.Application.DTOs.Analytics;

namespace Tars.Application.Interfaces.Services;

public interface IAnalyticsService
{
    /// <summary>days must be 1, 7, 30 or 90 (see AnalyticsMath.IsAllowedDays).</summary>
    Task<AnalyticsDto> GetAsync(int days, int? projectId, CancellationToken ct = default);
}
