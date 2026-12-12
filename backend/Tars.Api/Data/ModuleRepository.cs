using System.Text.RegularExpressions;
using Dapper;
using Tars.Api.Models;

namespace Tars.Api.Data;

public sealed class ModuleRepository(IDbConnectionFactory db)
{
    public async Task<List<ProjectModule>> GetByProjectAsync(int projectId)
    {
        using var c = db.Create();
        return (await c.QueryAsync<ProjectModule>("""
            SELECT m.ModuleId, m.ProjectId, m.ModuleName, m.Description, m.Tags, m.RoutePattern,
                   m.BrdFileName, m.ChunkCount, m.BrdPageCount, m.BrdOcrPages, m.UploadedAt,
                   (SELECT COUNT(*) FROM dbo.ModuleDocImages i WHERE i.ModuleId = m.ModuleId) AS ImageCount
            FROM dbo.ProjectModules m
            WHERE m.ProjectId = @projectId
            ORDER BY m.ModuleName
            """, new { projectId })).ToList();
    }

    public async Task<ProjectModule?> GetAsync(int moduleId)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<ProjectModule>("""
            SELECT m.ModuleId, m.ProjectId, m.ModuleName, m.Description, m.Tags, m.RoutePattern,
                   m.BrdFileName, m.ChunkCount, m.BrdPageCount, m.BrdOcrPages, m.UploadedAt,
                   (SELECT COUNT(*) FROM dbo.ModuleDocImages i WHERE i.ModuleId = m.ModuleId) AS ImageCount
            FROM dbo.ProjectModules m
            WHERE m.ModuleId = @moduleId
            """, new { moduleId });
    }

    public async Task<int> CreateAsync(int projectId, string moduleName, string? description, string? tags, string? routePattern)
    {
        using var c = db.Create();
        return await c.ExecuteScalarAsync<int>("""
            INSERT INTO dbo.ProjectModules (ProjectId, ModuleName, Description, Tags, RoutePattern)
            OUTPUT INSERTED.ModuleId
            VALUES (@projectId, @moduleName, @description, @tags, @routePattern)
            """, new { projectId, moduleName, description, tags, routePattern });
    }

    public async Task<bool> UpdateAsync(int projectId, int moduleId, string moduleName, string? description, string? tags, string? routePattern)
    {
        using var c = db.Create();
        return await c.ExecuteAsync("""
            UPDATE dbo.ProjectModules
            SET ModuleName = @moduleName,
                Description = @description,
                Tags = @tags,
                RoutePattern = @routePattern
            WHERE ModuleId = @moduleId AND ProjectId = @projectId
            """, new { projectId, moduleId, moduleName, description, tags, routePattern }) > 0;
    }

    public async Task<bool> DeleteAsync(int projectId, int moduleId)
    {
        using var c = await db.OpenAsync();
        using var tx = c.BeginTransaction();
        await c.ExecuteAsync("UPDATE dbo.ChatSessions SET ModuleId = NULL WHERE ModuleId = @moduleId", new { moduleId }, tx);
        var n = await c.ExecuteAsync("DELETE FROM dbo.ProjectModules WHERE ModuleId = @moduleId AND ProjectId = @projectId", new { projectId, moduleId }, tx);
        tx.Commit();
        return n > 0;
    }

    public Task<List<ModuleDocChunk>> ReplaceDocumentAsync(int moduleId, string fileName, IReadOnlyList<ModuleDocChunk> chunks, int pageCount, int ocrPages) =>
        ReplaceDocumentAsync(moduleId, fileName, pageCount, ocrPages, _ => Task.FromResult(chunks));

    public async Task<List<ModuleDocChunk>> ReplaceDocumentAsync(
        int moduleId,
        string fileName,
        int pageCount,
        int ocrPages,
        Func<System.Data.IDbTransaction, Task<IReadOnlyList<ModuleDocChunk>>> prepareChunksAsync)
    {
        using var c = await db.OpenAsync();
        using var tx = c.BeginTransaction();
        await LockModuleAsync(c, tx, moduleId);
        var chunks = await prepareChunksAsync(tx);
        await c.ExecuteAsync("DELETE FROM dbo.ModuleDocChunks WHERE ModuleId = @moduleId AND DocumentName = @fileName", new { moduleId, fileName }, tx);
        if (chunks.Count > 0)
        {
            await c.ExecuteAsync(
                "INSERT INTO dbo.ModuleDocChunks(ModuleId,ChunkIndex,SectionTitle,ChunkText,StartPage,EndPage,DocumentName,ImageIdsJson) " +
                "VALUES(@ModuleId,@ChunkIndex,@SectionTitle,@ChunkText,@StartPage,@EndPage,@DocumentName,@ImageIdsJson)",
                chunks.Select(x => new { x.ModuleId, x.ChunkIndex, x.SectionTitle, x.ChunkText, x.StartPage, x.EndPage, DocumentName = fileName, x.ImageIdsJson }), tx);
        }
        var idRows = chunks.Count == 0
            ? []
            : (await c.QueryAsync<(int ChunkId, int ChunkIndex)>(
                "SELECT ChunkId, ChunkIndex FROM dbo.ModuleDocChunks WHERE ModuleId = @moduleId AND DocumentName = @fileName ORDER BY ChunkIndex",
                new { moduleId, fileName }, tx)).ToList();
        await RefreshTotalsAsync(c, tx, moduleId, new ModuleDocumentDto { ModuleId = moduleId, FileName = fileName, ChunkCount = chunks.Count, PageCount = pageCount, OcrPages = ocrPages, UploadedAt = DateTime.UtcNow });
        tx.Commit();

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

    public async Task<List<string>> GetMatchingDocumentNamesAsync(int moduleId, string fileName)
    {
        using var c = db.Create();
        return (await c.QueryAsync<string>(
            "SELECT DISTINCT DocumentName FROM dbo.ModuleDocChunks WHERE ModuleId = @moduleId AND DocumentName = @fileName AND DocumentName IS NOT NULL",
            new { moduleId, fileName })).ToList();
    }

    public async Task<bool> RemoveDocumentAsync(int moduleId, string fileName)
    {
        using var c = await db.OpenAsync();
        using var tx = c.BeginTransaction();
        await LockModuleAsync(c, tx, moduleId);
        var n = await c.ExecuteAsync("DELETE FROM dbo.ModuleDocChunks WHERE ModuleId = @moduleId AND DocumentName = @fileName", new { moduleId, fileName }, tx);
        await c.ExecuteAsync("DELETE FROM dbo.ModuleDocImages WHERE ModuleId = @moduleId AND DocumentName = @fileName", new { moduleId, fileName }, tx);
        await c.ExecuteAsync("DELETE FROM dbo.ModuleDocumentFiles WHERE ModuleId = @moduleId AND FileName = @fileName", new { moduleId, fileName }, tx);
        if (n > 0) await RefreshTotalsAsync(c, tx, moduleId, null);
        tx.Commit();
        return n > 0;
    }

    private static Task LockModuleAsync(System.Data.IDbConnection c, System.Data.IDbTransaction tx, int moduleId) =>
        c.ExecuteAsync("SELECT 1 FROM dbo.ProjectModules WITH (UPDLOCK, HOLDLOCK) WHERE ModuleId = @moduleId", new { moduleId }, tx);

    private static async Task RefreshTotalsAsync(System.Data.IDbConnection c, System.Data.IDbTransaction tx, int moduleId, ModuleDocumentDto? justIndexed)
    {
        var docs = await QueryDocumentsAsync(c, tx, null, moduleId);
        if (justIndexed is not null)
        {
            docs.RemoveAll(d => d.FileName == justIndexed.FileName);
            docs.Add(justIndexed);
        }
        var latest = docs.OrderByDescending(d => d.UploadedAt ?? DateTime.MinValue).FirstOrDefault();
        int? Sum(Func<ModuleDocumentDto, int?> f) => docs.Any(d => f(d) is not null) ? docs.Sum(d => f(d) ?? 0) : null;
        await c.ExecuteAsync(
            "UPDATE dbo.ProjectModules SET BrdFileName=@fileName, ChunkCount=@chunks, UploadedAt=@uploadedAt, BrdPageCount=@pages, BrdOcrPages=@ocr WHERE ModuleId=@moduleId",
            new { moduleId, fileName = latest?.FileName, chunks = docs.Sum(d => d.ChunkCount), uploadedAt = latest?.UploadedAt, pages = Sum(d => d.PageCount), ocr = Sum(d => d.OcrPages) }, tx);
    }

    public async Task<List<ModuleDocumentDto>> GetDocumentsAsync(int projectId)
    {
        using var c = db.Create();
        return await QueryDocumentsAsync(c, null, projectId, null);
    }

    private static async Task<List<ModuleDocumentDto>> QueryDocumentsAsync(System.Data.IDbConnection c, System.Data.IDbTransaction? tx, int? projectId, int? moduleId) =>
        (await c.QueryAsync<ModuleDocumentDto>("""
            SELECT g.ModuleId, g.FileName, g.ChunkCount,
                   (SELECT COUNT(*) FROM dbo.ModuleDocImages i WHERE i.ModuleId = g.ModuleId AND i.DocumentName = g.FileName) AS ImageCount,
                   u.PageCount, u.OcrPages, u.EmbeddingMode, u.UploadedAt
            FROM (SELECT d.ModuleId, d.DocumentName AS FileName, COUNT(*) AS ChunkCount, MIN(d.ChunkId) AS FirstChunk
                  FROM dbo.ModuleDocChunks d JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
                  WHERE (@projectId IS NULL OR m.ProjectId = @projectId) AND (@moduleId IS NULL OR d.ModuleId = @moduleId)
                  GROUP BY d.ModuleId, d.DocumentName) g
            OUTER APPLY (SELECT TOP 1 b.PageCount, b.OcrPages, b.EmbeddingMode, b.UploadedAt FROM dbo.BrdUploads b
                         WHERE b.ModuleId = g.ModuleId AND b.FileName = g.FileName AND b.Status = N'Indexed'
                         ORDER BY b.UploadedAt DESC, b.UploadId DESC) u
            ORDER BY g.ModuleId, g.FirstChunk
            """, new { projectId, moduleId }, tx)).ToList();

    public async Task<List<ModuleDocChunk>> GetChunksAsync(int moduleId)
    {
        using var c = db.Create();
        return (await c.QueryAsync<ModuleDocChunk>(
            "SELECT ChunkId, ModuleId, ChunkIndex, SectionTitle, ChunkText, StartPage, EndPage, DocumentName, ImageIdsJson " +
            "FROM dbo.ModuleDocChunks WHERE ModuleId = @moduleId ORDER BY DocumentName, ChunkIndex",
            new { moduleId })).ToList();
    }

    public Task<List<ModuleDocChunk>> GetChunkSummariesAsync(int moduleId) => GetChunksAsync(moduleId);

    public async Task<List<ProjectChunk>> GetProjectChunksAsync(int projectId, int? moduleId = null)
    {
        using var c = db.Create();
        return (await c.QueryAsync<ProjectChunk>("""
            SELECT d.ChunkId, d.ModuleId, m.ModuleName, d.ChunkIndex, d.SectionTitle, d.ChunkText, d.StartPage, d.EndPage, d.DocumentName, d.ImageIdsJson
            FROM dbo.ModuleDocChunks d JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
            WHERE m.ProjectId = @projectId AND (@moduleId IS NULL OR d.ModuleId = @moduleId)
            ORDER BY d.ModuleId, d.DocumentName, d.ChunkIndex
            """, new { projectId, moduleId })).ToList();
    }

    public async Task<List<ProjectChunk>> GetChunksByIdsAsync(IEnumerable<int> chunkIds)
    {
        var ids = chunkIds.Distinct().ToArray();
        if (ids.Length == 0) return [];
        using var c = db.Create();
        var result = new List<ProjectChunk>(ids.Length);
        foreach (var batch in ids.Chunk(500))
        {
            var rows = await c.QueryAsync<ProjectChunk>(
                "SELECT d.ChunkId, d.ModuleId, m.ModuleName, d.ChunkIndex, d.SectionTitle, d.ChunkText, d.StartPage, d.EndPage, d.DocumentName, d.ImageIdsJson " +
                "FROM dbo.ModuleDocChunks d JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId " +
                "WHERE d.ChunkId IN @ids",
                new { ids = batch });
            result.AddRange(rows);
        }
        return result;
    }

    public async Task<List<ProjectChunk>> GetSectionFamilyChunksAsync(int moduleId, string? documentName, string sectionFamily)
    {
        using var c = db.Create();
        var docName = string.IsNullOrWhiteSpace(documentName) ? null : documentName;
        var sql =
            "SELECT d.ChunkId, d.ModuleId, m.ModuleName, d.ChunkIndex, d.SectionTitle, d.ChunkText, d.StartPage, d.EndPage, d.DocumentName, d.ImageIdsJson " +
            "FROM dbo.ModuleDocChunks d JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId " +
            "WHERE d.ModuleId = @moduleId AND ((@docName IS NULL AND d.DocumentName IS NULL) OR d.DocumentName = @docName) ";
        if (string.IsNullOrEmpty(sectionFamily))
        {
            sql += "AND (d.SectionTitle IS NULL OR d.SectionTitle = N'') ORDER BY d.ChunkIndex";
            return (await c.QueryAsync<ProjectChunk>(sql, new { moduleId, docName })).ToList();
        }
        sql += "AND (d.SectionTitle = @sectionFamily OR d.SectionTitle LIKE @familyPrefix ESCAPE N'\\') ORDER BY d.ChunkIndex";
        var familyPrefix = EscapeLike(sectionFamily) + " › %";
        return (await c.QueryAsync<ProjectChunk>(sql, new { moduleId, docName, sectionFamily, familyPrefix })).ToList();
    }

    public async Task<List<ProjectSearchMetaRow>> GetProjectMetadataForSearchAsync(int projectId)
    {
        using var c = db.Create();
        return (await c.QueryAsync<ProjectSearchMetaRow>(
            "SELECT d.ModuleId, m.ModuleName, d.DocumentName, d.SectionTitle, d.ChunkText " +
            "FROM dbo.ModuleDocChunks d JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId " +
            "WHERE m.ProjectId = @projectId ORDER BY d.ModuleId, d.DocumentName, d.ChunkIndex",
            new { projectId })).ToList();
    }

    public async Task<List<ModuleVocabRow>> GetModuleVocabularyRowsAsync(int moduleId)
    {
        using var c = db.Create();
        return (await c.QueryAsync<ModuleVocabRow>(
            "SELECT SectionTitle, ChunkText FROM dbo.ModuleDocChunks WHERE ModuleId = @moduleId ORDER BY DocumentName, ChunkIndex",
            new { moduleId })).ToList();
    }

    public Task<List<BackfillChunkRow>> GetAllChunksForBackfillAsync(int batchSize, int afterChunkId) =>
        GetAllChunksForBackfillAsync(batchSize, afterChunkId, projectId: null);

    public async Task<List<BackfillChunkRow>> GetAllChunksForBackfillAsync(int batchSize, int afterChunkId, int? projectId)
    {
        using var c = db.Create();
        return (await c.QueryAsync<BackfillChunkRow>(
            "SELECT TOP (@batchSize) d.ChunkId, d.ModuleId, m.ProjectId, m.ModuleName, d.ChunkIndex, d.SectionTitle, d.ChunkText, d.StartPage, d.EndPage, d.DocumentName, d.ImageIdsJson " +
            "FROM dbo.ModuleDocChunks d JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId " +
            "WHERE d.ChunkId > @afterChunkId AND (@projectId IS NULL OR m.ProjectId = @projectId) " +
            "ORDER BY d.ChunkId",
            new { batchSize = Math.Max(1, batchSize), afterChunkId, projectId })).ToList();
    }

    public async Task<int> GetOrCreateDefaultModuleIdAsync(int projectId)
    {
        using var c = await db.OpenAsync();
        using var tx = c.BeginTransaction();
        await c.ExecuteAsync("SELECT 1 FROM dbo.Projects WITH (UPDLOCK, HOLDLOCK) WHERE ProjectId = @projectId", new { projectId }, tx);
        var existing = await c.QueryFirstOrDefaultAsync<int?>(
            "SELECT TOP 1 ModuleId FROM dbo.ProjectModules WHERE ProjectId = @projectId ORDER BY ModuleId",
            new { projectId }, tx);
        if (existing is int id)
        {
            tx.Commit();
            return id;
        }
        var created = await c.ExecuteScalarAsync<int>("""
            INSERT INTO dbo.ProjectModules (ProjectId, ModuleName, Description)
            OUTPUT INSERTED.ModuleId
            VALUES (@projectId, N'Project Knowledge', N'Default project document library')
            """, new { projectId }, tx);
        tx.Commit();
        return created;
    }

    public async Task<List<int>> FindProjectDocumentModuleIdsAsync(int projectId, string fileName)
    {
        using var c = db.Create();
        return (await c.QueryAsync<int>("""
            SELECT DISTINCT m.ModuleId
            FROM dbo.ProjectModules m
            WHERE m.ProjectId = @projectId
              AND (
                   EXISTS (SELECT 1 FROM dbo.ModuleDocChunks d WHERE d.ModuleId = m.ModuleId AND d.DocumentName = @fileName)
                OR EXISTS (SELECT 1 FROM dbo.ModuleDocImages i WHERE i.ModuleId = m.ModuleId AND i.DocumentName = @fileName)
                OR EXISTS (SELECT 1 FROM dbo.ModuleDocumentFiles f WHERE f.ModuleId = m.ModuleId AND f.FileName = @fileName)
              )
            """, new { projectId, fileName })).ToList();
    }

    public async Task<bool> RemoveProjectDocumentAsync(int projectId, string fileName)
    {
        var modIds = await FindProjectDocumentModuleIdsAsync(projectId, fileName);
        var removed = false;
        foreach (var mid in modIds)
        {
            if (await RemoveDocumentAsync(mid, fileName))
                removed = true;
        }
        return removed;
    }

    public async Task<List<ProjectChunk>> GetProjectChunksFilteredAsync(int projectId, string? documentName = null)
    {
        using var c = db.Create();
        var docFilter = string.IsNullOrWhiteSpace(documentName) ? null : documentName.Trim();
        return (await c.QueryAsync<ProjectChunk>("""
            SELECT d.ChunkId, d.ModuleId, m.ModuleName, d.ChunkIndex, d.SectionTitle, d.ChunkText, d.StartPage, d.EndPage, d.DocumentName, d.ImageIdsJson
            FROM dbo.ModuleDocChunks d JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
            WHERE m.ProjectId = @projectId AND (@docFilter IS NULL OR d.DocumentName = @docFilter)
            ORDER BY d.DocumentName, d.ChunkIndex
            """, new { projectId, docFilter })).ToList();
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
