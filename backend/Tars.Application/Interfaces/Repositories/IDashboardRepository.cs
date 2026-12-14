using Tars.Application.DTOs.Dashboard;

namespace Tars.Application.Interfaces.Repositories;

public interface IDashboardRepository
{
    Task<DashboardCountsRow> GetCountsAsync();
}
