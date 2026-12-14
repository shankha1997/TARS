using System.Data;
using Dapper;
using Tars.Application.DTOs.Dashboard;
using Tars.Application.Interfaces.Repositories;

namespace Tars.Infrastructure.Persistence;

public sealed class DashboardRepository(IDbConnectionFactory db) : IDashboardRepository
{
    public async Task<DashboardCountsRow> GetCountsAsync()
    {
        using var c = db.Create();
        return await c.QuerySingleAsync<DashboardCountsRow>(
            "dbo.usp_Dashboard_GetCounts",
            commandType: CommandType.StoredProcedure);
    }
}
