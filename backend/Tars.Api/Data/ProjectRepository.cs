using Dapper;
using Tars.Api.Models;

namespace Tars.Api.Data;

public sealed class ProjectRepository(IDbConnectionFactory db)
{
    private const string ListSql = """
        SELECT p.ProjectId, p.ProjectCode, p.ProjectName, p.Description, p.ProjectApiKeyPrefix,
               p.DefaultModel, p.DefaultAnalysisMode, p.StrictnessThreshold, p.IncludeVisualExamples,
               p.IsActive, p.CreatedAt, p.UpdatedAt,
               (SELECT COUNT(DISTINCT d.DocumentName)
                FROM dbo.ModuleDocChunks d
                JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
                WHERE m.ProjectId = p.ProjectId) AS DocumentCount,
               (SELECT COUNT(*)
                FROM dbo.ModuleDocChunks d
                JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
                WHERE m.ProjectId = p.ProjectId) AS ChunkCount,
               (SELECT COUNT(*)
                FROM dbo.ModuleDocImages i
                JOIN dbo.ProjectModules m ON m.ModuleId = i.ModuleId
                WHERE m.ProjectId = p.ProjectId) AS ImageCount,
               (SELECT COUNT(*) FROM dbo.ChatSessions s WHERE s.ProjectId = p.ProjectId) AS ChatSessionCount
        FROM dbo.Projects p
        """;

    public async Task<List<ProjectDto>> GetAllAsync()
    {
        using var c = db.Create();
        return (await c.QueryAsync<ProjectDto>(ListSql + " ORDER BY p.ProjectName")).ToList();
    }

    public async Task<ProjectDto?> GetDtoAsync(int projectId)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<ProjectDto>(ListSql + " WHERE p.ProjectId = @projectId", new { projectId });
    }

    public async Task<Project?> GetAsync(int projectId)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<Project>("SELECT * FROM dbo.Projects WHERE ProjectId = @projectId", new { projectId });
    }

    public async Task<Project?> GetByCodeAsync(string code)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<Project>("SELECT * FROM dbo.Projects WHERE ProjectCode = @code", new { code });
    }

    public async Task<int> CreateAsync(ProjectUpsertDto d, string apiKeyHash, string apiKeyPrefix, string apiKeyEnc)
    {
        using var c = db.Create();
        return await c.ExecuteScalarAsync<int>("""
            INSERT INTO dbo.Projects
                (ProjectCode, ProjectName, Description, ProjectApiKeyHash, ProjectApiKeyPrefix, ProjectApiKeyEnc,
                 DefaultModel, DefaultAnalysisMode, StrictnessThreshold, IncludeVisualExamples, IsActive)
            OUTPUT INSERTED.ProjectId
            VALUES
                (@ProjectCode, @ProjectName, @Description, @apiKeyHash, @apiKeyPrefix, @apiKeyEnc,
                 @DefaultModel, @DefaultAnalysisMode, @StrictnessThreshold, @IncludeVisualExamples, @IsActive)
            """,
            new
            {
                d.ProjectCode,
                d.ProjectName,
                d.Description,
                apiKeyHash,
                apiKeyPrefix,
                apiKeyEnc,
                d.DefaultModel,
                DefaultAnalysisMode = AnalysisModes.Normalize(d.DefaultAnalysisMode),
                d.StrictnessThreshold,
                d.IncludeVisualExamples,
                d.IsActive
            });
    }

    public async Task<bool> UpdateAsync(int projectId, ProjectUpsertDto d)
    {
        using var c = db.Create();
        return await c.ExecuteAsync("""
            UPDATE dbo.Projects
            SET ProjectCode = @ProjectCode,
                ProjectName = @ProjectName,
                Description = @Description,
                DefaultModel = @DefaultModel,
                DefaultAnalysisMode = @DefaultAnalysisMode,
                StrictnessThreshold = @StrictnessThreshold,
                IncludeVisualExamples = @IncludeVisualExamples,
                IsActive = @IsActive,
                UpdatedAt = SYSUTCDATETIME()
            WHERE ProjectId = @projectId
            """,
            new
            {
                projectId,
                d.ProjectCode,
                d.ProjectName,
                d.Description,
                d.DefaultModel,
                DefaultAnalysisMode = AnalysisModes.Normalize(d.DefaultAnalysisMode),
                d.StrictnessThreshold,
                d.IncludeVisualExamples,
                d.IsActive
            }) > 0;
    }

    public async Task<bool> UpdateApiKeyAsync(int projectId, string apiKeyHash, string apiKeyPrefix, string apiKeyEnc)
    {
        using var c = db.Create();
        return await c.ExecuteAsync("""
            UPDATE dbo.Projects
            SET ProjectApiKeyHash = @apiKeyHash,
                ProjectApiKeyPrefix = @apiKeyPrefix,
                ProjectApiKeyEnc = @apiKeyEnc,
                UpdatedAt = SYSUTCDATETIME()
            WHERE ProjectId = @projectId
            """, new { projectId, apiKeyHash, apiKeyPrefix, apiKeyEnc }) > 0;
    }

    public async Task<bool> DeleteAsync(int projectId)
    {
        using var c = db.Create();
        return await c.ExecuteAsync("DELETE FROM dbo.Projects WHERE ProjectId = @projectId", new { projectId }) > 0;
    }
}
