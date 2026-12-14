using Tars.Application.DTOs.Usage;
using Tars.Domain.Entities;

namespace Tars.Application.Interfaces.Repositories;

public interface IUsageRepository
{
    Task LogAsync(ApiUsageLog entry);
    Task<List<UsageModelWindowRow>> GetModelWindowsAsync(int? projectId = null);
    Task<UsageTotalsRow> GetWindowTotalsAsync(int? projectId, int days);
    Task<List<UsageDailyAggRow>> GetDailySeriesAsync(int? projectId, int days);
    Task<List<ProjectUsageRowDto>> GetByProjectAsync(int? projectId, int days);
}
