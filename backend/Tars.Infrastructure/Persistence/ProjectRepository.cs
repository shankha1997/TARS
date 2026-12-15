using Dapper;
using Tars.Application.DTOs.Projects;
using Tars.Application.Interfaces.Repositories;
using Tars.Domain.Catalog;
using Tars.Domain.Entities;
using Tars.Infrastructure.External.Supabase;

namespace Tars.Infrastructure.Persistence;

public sealed class ProjectRepository(IDbConnectionFactory db, ISupabaseStorageService storage) : IProjectRepository
{
    public async Task<List<ProjectDto>> GetAllAsync()
    {
        const string sql = """
            SELECT p.project_id AS "ProjectId",
                   p.project_code AS "ProjectCode",
                   p.project_name AS "ProjectName",
                   p.description AS "Description",
                   p.project_api_key_prefix AS "ProjectApiKeyPrefix",
                   p.default_model AS "DefaultModel",
                   p.default_analysis_mode AS "DefaultAnalysisMode",
                   p.strictness_threshold AS "StrictnessThreshold",
                   p.include_visual_examples AS "IncludeVisualExamples",
                   p.is_active AS "IsActive",
                   p.created_at AS "CreatedAt",
                   p.updated_at AS "UpdatedAt",
                   (SELECT COUNT(DISTINCT d.document_name)::int
                    FROM public.module_doc_chunks d
                    JOIN public.project_modules m ON m.module_id = d.module_id
                    WHERE m.project_id = p.project_id) AS "DocumentCount",
                   (SELECT COUNT(*)::int
                    FROM public.module_doc_chunks d
                    JOIN public.project_modules m ON m.module_id = d.module_id
                    WHERE m.project_id = p.project_id) AS "ChunkCount",
                   (SELECT COUNT(*)::int
                    FROM public.module_doc_images i
                    JOIN public.project_modules m ON m.module_id = i.module_id
                    WHERE m.project_id = p.project_id) AS "ImageCount",
                   (SELECT COUNT(*)::int FROM public.chat_sessions s WHERE s.project_id = p.project_id) AS "ChatSessionCount"
            FROM public.projects p
            ORDER BY p.project_name;
            """;

        using var c = await db.OpenAsync();
        return (await c.QueryAsync<ProjectDto>(sql)).ToList();
    }

    public async Task<ProjectDto?> GetDtoAsync(int projectId)
    {
        const string sql = """
            SELECT p.project_id AS "ProjectId",
                   p.project_code AS "ProjectCode",
                   p.project_name AS "ProjectName",
                   p.description AS "Description",
                   p.project_api_key_prefix AS "ProjectApiKeyPrefix",
                   p.default_model AS "DefaultModel",
                   p.default_analysis_mode AS "DefaultAnalysisMode",
                   p.strictness_threshold AS "StrictnessThreshold",
                   p.include_visual_examples AS "IncludeVisualExamples",
                   p.is_active AS "IsActive",
                   p.created_at AS "CreatedAt",
                   p.updated_at AS "UpdatedAt",
                   (SELECT COUNT(DISTINCT d.document_name)::int
                    FROM public.module_doc_chunks d
                    JOIN public.project_modules m ON m.module_id = d.module_id
                    WHERE m.project_id = p.project_id) AS "DocumentCount",
                   (SELECT COUNT(*)::int
                    FROM public.module_doc_chunks d
                    JOIN public.project_modules m ON m.module_id = d.module_id
                    WHERE m.project_id = p.project_id) AS "ChunkCount",
                   (SELECT COUNT(*)::int
                    FROM public.module_doc_images i
                    JOIN public.project_modules m ON m.module_id = i.module_id
                    WHERE m.project_id = p.project_id) AS "ImageCount",
                   (SELECT COUNT(*)::int FROM public.chat_sessions s WHERE s.project_id = p.project_id) AS "ChatSessionCount"
            FROM public.projects p
            WHERE p.project_id = @ProjectId;
            """;

        using var c = await db.OpenAsync();
        return await c.QuerySingleOrDefaultAsync<ProjectDto>(sql, new { ProjectId = projectId });
    }

    public async Task<Project?> GetAsync(int projectId)
    {
        const string sql = """
            SELECT project_id AS "ProjectId",
                   project_code AS "ProjectCode",
                   project_name AS "ProjectName",
                   description AS "Description",
                   project_api_key_hash AS "ProjectApiKeyHash",
                   project_api_key_prefix AS "ProjectApiKeyPrefix",
                   project_api_key_enc AS "ProjectApiKeyEnc",
                   default_model AS "DefaultModel",
                   default_analysis_mode AS "DefaultAnalysisMode",
                   strictness_threshold AS "StrictnessThreshold",
                   include_visual_examples AS "IncludeVisualExamples",
                   is_active AS "IsActive",
                   created_at AS "CreatedAt",
                   updated_at AS "UpdatedAt"
            FROM public.projects
            WHERE project_id = @ProjectId;
            """;

        using var c = await db.OpenAsync();
        return await c.QuerySingleOrDefaultAsync<Project>(sql, new { ProjectId = projectId });
    }

    public async Task<Project?> GetByCodeAsync(string code)
    {
        const string sql = """
            SELECT project_id AS "ProjectId",
                   project_code AS "ProjectCode",
                   project_name AS "ProjectName",
                   description AS "Description",
                   project_api_key_hash AS "ProjectApiKeyHash",
                   project_api_key_prefix AS "ProjectApiKeyPrefix",
                   project_api_key_enc AS "ProjectApiKeyEnc",
                   default_model AS "DefaultModel",
                   default_analysis_mode AS "DefaultAnalysisMode",
                   strictness_threshold AS "StrictnessThreshold",
                   include_visual_examples AS "IncludeVisualExamples",
                   is_active AS "IsActive",
                   created_at AS "CreatedAt",
                   updated_at AS "UpdatedAt"
            FROM public.projects
            WHERE project_code = @ProjectCode;
            """;

        using var c = await db.OpenAsync();
        return await c.QuerySingleOrDefaultAsync<Project>(sql, new { ProjectCode = code });
    }

    public async Task<int> CreateAsync(ProjectUpsertDto d, string apiKeyHash, string apiKeyPrefix, string apiKeyEnc)
    {
        const string sql = """
            INSERT INTO public.projects
                (project_code, project_name, description, project_api_key_hash, project_api_key_prefix, project_api_key_enc,
                 default_model, default_analysis_mode, strictness_threshold, include_visual_examples, is_active)
            VALUES
                (@ProjectCode, @ProjectName, @Description, @ApiKeyHash, @ApiKeyPrefix, @ApiKeyEnc,
                 @DefaultModel, @DefaultAnalysisMode, @StrictnessThreshold, @IncludeVisualExamples, @IsActive)
            RETURNING project_id;
            """;

        using var c = await db.OpenAsync();
        return await c.ExecuteScalarAsync<int>(sql, new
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
        });
    }

    public async Task<bool> UpdateAsync(int projectId, ProjectUpsertDto d)
    {
        const string sql = """
            UPDATE public.projects
            SET project_code            = @ProjectCode,
                project_name            = @ProjectName,
                description             = @Description,
                default_model           = @DefaultModel,
                default_analysis_mode   = @DefaultAnalysisMode,
                strictness_threshold    = @StrictnessThreshold,
                include_visual_examples = @IncludeVisualExamples,
                is_active               = @IsActive,
                updated_at              = now()
            WHERE project_id = @ProjectId;
            """;

        using var c = await db.OpenAsync();
        var affected = await c.ExecuteAsync(sql, new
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
        });
        return affected > 0;
    }

    public async Task<bool> UpdateApiKeyAsync(int projectId, string apiKeyHash, string apiKeyPrefix, string apiKeyEnc)
    {
        const string sql = """
            UPDATE public.projects
            SET project_api_key_hash   = @ApiKeyHash,
                project_api_key_prefix = @ApiKeyPrefix,
                project_api_key_enc    = @ApiKeyEnc,
                updated_at             = now()
            WHERE project_id = @ProjectId;
            """;

        using var c = await db.OpenAsync();
        var affected = await c.ExecuteAsync(sql, new
        {
            ProjectId = projectId,
            ApiKeyHash = apiKeyHash,
            ApiKeyPrefix = apiKeyPrefix,
            ApiKeyEnc = apiKeyEnc
        });
        return affected > 0;
    }

    public async Task<bool> DeleteAsync(int projectId)
    {
        const string collectStorageSql = """
            SELECT f.storage_bucket AS "Bucket", f.storage_path AS "Path"
            FROM public.module_document_files f
            JOIN public.project_modules m ON m.module_id = f.module_id
            WHERE m.project_id = @ProjectId
            UNION ALL
            SELECT i.storage_bucket AS "Bucket", i.storage_path AS "Path"
            FROM public.module_doc_images i
            JOIN public.project_modules m ON m.module_id = i.module_id
            WHERE m.project_id = @ProjectId;
            """;

        using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        var objects = (await conn.QueryAsync<(string Bucket, string Path)>(collectStorageSql, new { ProjectId = projectId }, tx)).ToList();
        var affected = await conn.ExecuteAsync("DELETE FROM public.projects WHERE project_id = @ProjectId;", new { ProjectId = projectId }, tx);

        await tx.CommitAsync();

        if (affected > 0 && objects.Count > 0)
            await storage.DeleteObjectsAsync(objects);

        return affected > 0;
    }
}
