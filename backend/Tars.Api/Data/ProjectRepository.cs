using Dapper;
using Tars.Api.Models;

namespace Tars.Api.Data;

public sealed class ProjectRepository(IDbConnectionFactory db)
{
    /// Listing never selects TestPassword — only a HasPassword flag.
    private const string ListSql = @"
        SELECT p.ProjectId, p.ProjectCode, p.ProjectName, p.BaseUrl, p.LoginUrl, p.TestUsername,
               CAST(CASE WHEN ISNULL(p.TestPassword, N'') <> N'' THEN 1 ELSE 0 END AS BIT) AS HasPassword,
               p.AuthStorageStatePath, p.TeamId, t.TeamName, t.LeadName, p.IsActive, p.CreatedAt, p.UpdatedAt,
               (SELECT COUNT(*) FROM dbo.ProjectModules m WHERE m.ProjectId = p.ProjectId) AS ModuleCount,
               (SELECT COUNT(*) FROM dbo.SupportTickets s WHERE s.ProjectId = p.ProjectId) AS TicketCount
        FROM dbo.Projects p LEFT JOIN dbo.Teams t ON t.TeamId = p.TeamId";

    public async Task<List<ProjectDto>> GetAllAsync()
    {
        using var c = db.Create();
        return (await c.QueryAsync<ProjectDto>(ListSql + " ORDER BY p.ProjectName")).ToList();
    }

    public async Task<ProjectDto?> GetDtoAsync(int projectId)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<ProjectDto>(ListSql + " WHERE p.ProjectId=@projectId", new { projectId });
    }

    /// Full entity including the test password — internal use only (Playwright).
    public async Task<Project?> GetAsync(int projectId)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<Project>("SELECT * FROM dbo.Projects WHERE ProjectId=@projectId", new { projectId });
    }

    public async Task<Project?> GetByCodeAsync(string code)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<Project>("SELECT * FROM dbo.Projects WHERE ProjectCode=@code", new { code });
    }

    public async Task<int> CreateAsync(ProjectUpsertDto d)
    {
        using var c = db.Create();
        return await c.ExecuteScalarAsync<int>(@"
            INSERT INTO dbo.Projects(ProjectCode,ProjectName,BaseUrl,LoginUrl,TestUsername,TestPassword,AuthStorageStatePath,TeamId,IsActive)
            OUTPUT INSERTED.ProjectId
            VALUES(@ProjectCode,@ProjectName,@BaseUrl,@LoginUrl,@TestUsername,@TestPassword,@AuthStorageStatePath,@TeamId,@IsActive)",
            new { d.ProjectCode, d.ProjectName, d.BaseUrl, d.LoginUrl, d.TestUsername,
                  TestPassword = string.IsNullOrEmpty(d.TestPassword) ? null : d.TestPassword,
                  d.AuthStorageStatePath, d.TeamId, d.IsActive });
    }

    /// Blank password keeps the stored one; ClearPassword removes it.
    public async Task<bool> UpdateAsync(int projectId, ProjectUpsertDto d)
    {
        using var c = db.Create();
        return await c.ExecuteAsync(@"
            UPDATE dbo.Projects SET ProjectCode=@ProjectCode, ProjectName=@ProjectName, BaseUrl=@BaseUrl, LoginUrl=@LoginUrl,
                   TestUsername=@TestUsername,
                   TestPassword = CASE WHEN @ClearPassword = 1 THEN NULL ELSE COALESCE(NULLIF(@TestPassword, N''), TestPassword) END,
                   AuthStorageStatePath=@AuthStorageStatePath, TeamId=@TeamId, IsActive=@IsActive, UpdatedAt=SYSUTCDATETIME()
            WHERE ProjectId=@projectId",
            new { projectId, d.ProjectCode, d.ProjectName, d.BaseUrl, d.LoginUrl, d.TestUsername, d.TestPassword, d.ClearPassword,
                  d.AuthStorageStatePath, d.TeamId, d.IsActive }) > 0;
    }

    /// Deletes the project with its modules, chunks, tickets and verification runs.
    public async Task<bool> DeleteAsync(int projectId)
    {
        using var c = await db.OpenAsync();
        using var tx = c.BeginTransaction();
        await c.ExecuteAsync("DELETE FROM dbo.SupportTickets WHERE ProjectId=@projectId", new { projectId }, tx);
        var n = await c.ExecuteAsync("DELETE FROM dbo.Projects WHERE ProjectId=@projectId", new { projectId }, tx);
        tx.Commit();
        return n > 0;
    }
}
