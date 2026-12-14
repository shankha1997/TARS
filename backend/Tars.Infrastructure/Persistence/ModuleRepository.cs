using System.Data;
using System.Text.RegularExpressions;
using Dapper;
using Tars.Application.DTOs.Documents;
using Tars.Application.Interfaces.Repositories;
using Tars.Domain.Entities;

namespace Tars.Infrastructure.Persistence;

public sealed class ModuleRepository(IDbConnectionFactory db) : IModuleRepository
{
    public async Task<List<ProjectModule>> GetByProjectAsync(int projectId)
    {
        using var c = db.Create();
        return (await c.QueryAsync<ProjectModule>(
            "dbo.usp_Modules_GetByProject",
            new { ProjectId = projectId },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public async Task<ProjectModule?> GetAsync(int moduleId)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<ProjectModule>(
            "dbo.usp_Modules_GetById",
            new { ModuleId = moduleId },
            commandType: CommandType.StoredProcedure);
    }

    public async Task<int> CreateAsync(int projectId, string moduleName, string? description, string? tags, string? routePattern)
    {
        using var c = db.Create();
        return await c.ExecuteScalarAsync<int>(
            "dbo.usp_Modules_Create",
            new
            {
                ProjectId = projectId,
                ModuleName = moduleName,
                Description = description,
                Tags = tags,
                RoutePattern = routePattern
            },
            commandType: CommandType.StoredProcedure);
    }

    public async Task<bool> UpdateAsync(int projectId, int moduleId, string moduleName, string? description, string? tags, string? routePattern)
    {
        using var c = db.Create();
        var affected = await c.ExecuteScalarAsync<int>(
            "dbo.usp_Modules_Update",
            new
            {
                ProjectId = projectId,
                ModuleId = moduleId,
                ModuleName = moduleName,
                Description = description,
                Tags = tags,
                RoutePattern = routePattern
            },
            commandType: CommandType.StoredProcedure);
        return affected > 0;
    }

    public async Task<bool> DeleteAsync(int projectId, int moduleId)
    {
        using var c = db.Create();
        var affected = await c.ExecuteScalarAsync<int>(
            "dbo.usp_Modules_Delete",
            new { ProjectId = projectId, ModuleId = moduleId },
            commandType: CommandType.StoredProcedure);
        return affected > 0;
    }

    public async Task<int> GetOrCreateDefaultModuleIdAsync(int projectId)
    {
        using var c = db.Create();
        return await c.ExecuteScalarAsync<int>(
            "dbo.usp_Modules_GetOrCreateDefault",
            new { ProjectId = projectId },
            commandType: CommandType.StoredProcedure);
    }

    public async Task<List<int>> FindProjectDocumentModuleIdsAsync(int projectId, string fileName)
    {
        using var c = db.Create();
        return (await c.QueryAsync<int>(
            "dbo.usp_Documents_FindModuleIds",
            new { ProjectId = projectId, FileName = fileName },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public async Task<List<string>> GetMatchingDocumentNamesAsync(int moduleId, string fileName)
    {
        using var c = db.Create();
        return (await c.QueryAsync<string>(
            "dbo.usp_Documents_GetMatchingNames",
            new { ModuleId = moduleId, FileName = fileName },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public async Task<bool> RemoveDocumentAsync(int moduleId, string fileName)
    {
        using var c = db.Create();
        var deleted = await c.ExecuteScalarAsync<int>(
            "dbo.usp_Documents_RemoveByModule",
            new { ModuleId = moduleId, FileName = fileName },
            commandType: CommandType.StoredProcedure);
        return deleted > 0;
    }

    public async Task<bool> RemoveProjectDocumentAsync(int projectId, string fileName)
    {
        using var c = db.Create();
        return await c.ExecuteScalarAsync<bool>(
            "dbo.usp_Documents_RemoveByProject",
            new { ProjectId = projectId, FileName = fileName },
            commandType: CommandType.StoredProcedure);
    }

    public async Task<List<ModuleDocChunk>> ReplaceDocumentAsync(
        int moduleId,
        string fileName,
        IReadOnlyList<ModuleDocChunk> chunks,
        int pageCount,
        int ocrPages)
    {
        using var conn = await db.OpenAsync();
        using var tx = conn.BeginTransaction();
        var result = await ReplaceChunksOnTransactionAsync(conn, tx, moduleId, fileName, chunks, pageCount, ocrPages);
        tx.Commit();
        return result;
    }

    public async Task<(List<ModuleDocChunk> Chunks, List<DocImageMeta> Images)> ReplaceDocumentWithImagesAsync(
        int moduleId,
        string fileName,
        int pageCount,
        int ocrPages,
        IReadOnlyList<ExtractedDocImage> images,
        Func<IReadOnlyList<DocImageMeta>, IReadOnlyList<ModuleDocChunk>> chunkBuilder)
    {
        using var conn = await db.OpenAsync();
        using var tx = conn.BeginTransaction();
        var savedImages = await DocumentImageRepository.ReplaceOnTransactionAsync(conn, tx, moduleId, fileName, images);
        var chunks = chunkBuilder(savedImages);
        var savedChunks = await ReplaceChunksOnTransactionAsync(conn, tx, moduleId, fileName, chunks, pageCount, ocrPages);
        tx.Commit();
        return (savedChunks, savedImages);
    }

    private static async Task<List<ModuleDocChunk>> ReplaceChunksOnTransactionAsync(
        IDbConnection conn,
        IDbTransaction tx,
        int moduleId,
        string fileName,
        IReadOnlyList<ModuleDocChunk> chunks,
        int pageCount,
        int ocrPages)
    {
        var idRows = (await conn.QueryAsync<(int ChunkId, int ChunkIndex)>(
            "dbo.usp_Documents_ReplaceChunks",
            new
            {
                ModuleId = moduleId,
                FileName = fileName,
                PageCount = pageCount,
                OcrPages = ocrPages,
                Chunks = TvpParameters.ChunkInsertList(chunks)
            },
            tx,
            commandType: CommandType.StoredProcedure)).ToList();

        var byIndex = idRows.ToDictionary(r => r.ChunkIndex, r => r.ChunkId);
        return chunks.Select(x => new ModuleDocChunk
        {
            ChunkId = byIndex[x.ChunkIndex],
            ModuleId = x.ModuleId,
            ChunkIndex = x.ChunkIndex,
            SectionTitle = x.SectionTitle,
            ChunkText = x.ChunkText,
            StartPage = x.StartPage,
            EndPage = x.EndPage,
            DocumentName = fileName,
            ImageIdsJson = x.ImageIdsJson
        }).ToList();
    }

    public async Task<List<ModuleDocumentDto>> GetDocumentsAsync(int projectId)
    {
        using var c = db.Create();
        return (await c.QueryAsync<ModuleDocumentDto>(
            "dbo.usp_Documents_List",
            new { ProjectId = projectId, ModuleId = (int?)null },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public async Task<List<ModuleDocChunk>> GetChunksAsync(int moduleId)
    {
        using var c = db.Create();
        return (await c.QueryAsync<ModuleDocChunk>(
            "dbo.usp_Chunks_GetByModule",
            new { ModuleId = moduleId },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public Task<List<ModuleDocChunk>> GetChunkSummariesAsync(int moduleId) => GetChunksAsync(moduleId);

    public async Task<List<ProjectChunk>> GetProjectChunksAsync(int projectId, int? moduleId = null)
    {
        using var c = db.Create();
        return (await c.QueryAsync<ProjectChunk>(
            "dbo.usp_Chunks_GetProjectChunks",
            new { ProjectId = projectId, ModuleId = moduleId },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public async Task<List<ProjectChunk>> GetProjectChunksFilteredAsync(int projectId, string? documentName = null)
    {
        using var c = db.Create();
        var docFilter = string.IsNullOrWhiteSpace(documentName) ? null : documentName.Trim();
        return (await c.QueryAsync<ProjectChunk>(
            "dbo.usp_Chunks_GetProjectFiltered",
            new { ProjectId = projectId, DocumentName = docFilter },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public async Task<List<ProjectChunk>> GetChunksByIdsAsync(IEnumerable<int> chunkIds)
    {
        var ids = chunkIds.Distinct().ToArray();
        if (ids.Length == 0) return [];
        using var c = db.Create();
        return (await c.QueryAsync<ProjectChunk>(
            "dbo.usp_Chunks_GetByIds",
            new { Ids = TvpParameters.IntIdList(ids) },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public async Task<List<ProjectChunk>> GetSectionFamilyChunksAsync(int moduleId, string? documentName, string sectionFamily)
    {
        using var c = db.Create();
        var docName = string.IsNullOrWhiteSpace(documentName) ? null : documentName;
        var family = string.IsNullOrEmpty(sectionFamily) ? null : sectionFamily;
        var prefix = family is null ? null : EscapeLike(family) + " › %";
        return (await c.QueryAsync<ProjectChunk>(
            "dbo.usp_Chunks_GetBySectionFamily",
            new
            {
                ModuleId = moduleId,
                DocumentName = docName,
                SectionFamily = family,
                FamilyPrefix = prefix
            },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public async Task<List<ProjectSearchMetaRow>> GetProjectMetadataForSearchAsync(int projectId)
    {
        using var c = db.Create();
        return (await c.QueryAsync<ProjectSearchMetaRow>(
            "dbo.usp_Chunks_GetProjectSearchMeta",
            new { ProjectId = projectId },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public async Task<List<ModuleVocabRow>> GetModuleVocabularyRowsAsync(int moduleId)
    {
        using var c = db.Create();
        return (await c.QueryAsync<ModuleVocabRow>(
            "dbo.usp_Chunks_GetModuleVocabulary",
            new { ModuleId = moduleId },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public Task<List<BackfillChunkRow>> GetAllChunksForBackfillAsync(int batchSize, int afterChunkId) =>
        GetAllChunksForBackfillAsync(batchSize, afterChunkId, projectId: null);

    public async Task<List<BackfillChunkRow>> GetAllChunksForBackfillAsync(int batchSize, int afterChunkId, int? projectId)
    {
        using var c = db.Create();
        return (await c.QueryAsync<BackfillChunkRow>(
            "dbo.usp_Chunks_GetAllForBackfill",
            new
            {
                BatchSize = Math.Max(1, batchSize),
                AfterChunkId = afterChunkId,
                ProjectId = projectId
            },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_").Replace("[", @"\[");

    public static string NormalizePath(string? p)
    {
        p = (p ?? "/").Trim();
        if (Uri.TryCreate(p, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
            p = u.AbsolutePath + u.Fragment;
        var hash = p.IndexOf("#/", StringComparison.Ordinal);
        if (hash >= 0) p = p[(hash + 1)..];
        var cut = p.IndexOfAny(['?', ';', '#']);
        if (cut >= 0) p = p[..cut];
        return ("/" + p.Trim('/')).ToLowerInvariant();
    }

    public static bool RouteMatches(string pattern, string normalizedPath)
    {
        var pat = NormalizePath(Regex.Replace(pattern ?? "", @"(?<=/):[^/]+", "*"));
        var rx = "^" + Regex.Escape(pat).Replace(@"\*\*", ".*").Replace(@"\*", "[^/]+") + "(/.*)?$";
        return Regex.IsMatch(normalizedPath, rx, RegexOptions.IgnoreCase);
    }
}
