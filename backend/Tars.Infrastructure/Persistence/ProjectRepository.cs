using System.Data;
using Dapper;
using Tars.Application.DTOs.Projects;
using Tars.Application.Interfaces.Repositories;
using Tars.Domain.Catalog;
using Tars.Domain.Entities;

namespace Tars.Infrastructure.Persistence;

public sealed class ProjectRepository(IDbConnectionFactory db) : IProjectRepository
{
    public async Task<List<ProjectDto>> GetAllAsync()
    {
        using var c = db.Create();
        return (await c.QueryAsync<ProjectDto>(
            "dbo.usp_Projects_List",
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public async Task<ProjectDto?> GetDtoAsync(int projectId)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<ProjectDto>(
            "dbo.usp_Projects_GetDtoById",
            new { ProjectId = projectId },
            commandType: CommandType.StoredProcedure);
    }

    public async Task<Project?> GetAsync(int projectId)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<Project>(
            "dbo.usp_Projects_GetById",
            new { ProjectId = projectId },
            commandType: CommandType.StoredProcedure);
    }

    public async Task<Project?> GetByCodeAsync(string code)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<Project>(
            "dbo.usp_Projects_GetByCode",
            new { ProjectCode = code },
            commandType: CommandType.StoredProcedure);
    }

    public async Task<int> CreateAsync(ProjectUpsertDto d, string apiKeyHash, string apiKeyPrefix, string apiKeyEnc)
    {
        using var c = db.Create();
        return await c.ExecuteScalarAsync<int>(
            "dbo.usp_Projects_Create",
            new
            {
                d.ProjectCode,
                d.ProjectName,
                d.Description,
                ApiKeyHash = apiKeyHash,
                ApiKeyPrefix = apiKeyPrefix,
                ApiKeyEnc = apiKeyEnc,
                d.DefaultModel,
                DefaultAnalysisMode = AnalysisModes.Normalize(d.DefaultAnalysisMode),
                d.StrictnessThreshold,
                d.IncludeVisualExamples,
                d.IsActive
            },
            commandType: CommandType.StoredProcedure);
    }

    public async Task<bool> UpdateAsync(int projectId, ProjectUpsertDto d)
    {
        using var c = db.Create();
        var affected = await c.ExecuteScalarAsync<int>(
            "dbo.usp_Projects_Update",
            new
            {
                ProjectId = projectId,
                d.ProjectCode,
                d.ProjectName,
                d.Description,
                d.DefaultModel,
                DefaultAnalysisMode = AnalysisModes.Normalize(d.DefaultAnalysisMode),
                d.StrictnessThreshold,
                d.IncludeVisualExamples,
                d.IsActive
            },
            commandType: CommandType.StoredProcedure);
        return affected > 0;
    }

    public async Task<bool> UpdateApiKeyAsync(int projectId, string apiKeyHash, string apiKeyPrefix, string apiKeyEnc)
    {
        using var c = db.Create();
        var affected = await c.ExecuteScalarAsync<int>(
            "dbo.usp_Projects_UpdateApiKey",
            new
            {
                ProjectId = projectId,
                ApiKeyHash = apiKeyHash,
                ApiKeyPrefix = apiKeyPrefix,
                ApiKeyEnc = apiKeyEnc
            },
            commandType: CommandType.StoredProcedure);
        return affected > 0;
    }

    public async Task<bool> DeleteAsync(int projectId)
    {
        using var c = db.Create();
        var affected = await c.ExecuteScalarAsync<int>(
            "dbo.usp_Projects_Delete",
            new { ProjectId = projectId },
            commandType: CommandType.StoredProcedure);
        return affected > 0;
    }
}
