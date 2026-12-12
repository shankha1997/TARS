using Dapper;

namespace Tars.Api.Data;

public sealed class DashboardRepository(IDbConnectionFactory db)
{
    public sealed record CountsRow(
        int Projects,
        int ActiveProjects,
        int Documents,
        int Chunks,
        int Images,
        int ChatSessions,
        int ChatMessages);

    public async Task<CountsRow> GetCountsAsync()
    {
        using var c = db.Create();
        return await c.QuerySingleAsync<CountsRow>("""
            SELECT (SELECT COUNT(ProjectId) FROM dbo.Projects) AS Projects,
                   (SELECT COUNT(ProjectId) FROM dbo.Projects WHERE IsActive = 1) AS ActiveProjects,
                   (SELECT COUNT(*) FROM (SELECT DISTINCT m.ProjectId, d.DocumentName FROM dbo.ModuleDocChunks d JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId) x) AS Documents,
                   (SELECT COUNT(*) FROM dbo.ModuleDocChunks) AS Chunks,
                   (SELECT COUNT(*) FROM dbo.ModuleDocImages) AS Images,
                   (SELECT COUNT(*) FROM dbo.ChatSessions) AS ChatSessions,
                   (SELECT COUNT(*) FROM dbo.ChatMessages) AS ChatMessages
            """);
    }
}
