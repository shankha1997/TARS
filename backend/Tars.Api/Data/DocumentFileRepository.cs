using Dapper;

namespace Tars.Api.Data;

/// Original uploaded documents, byte for byte (dbo.ModuleDocumentFiles), so the help assistant can hand out the real file
/// instead of a summary (spec docs/sdd/specs/assistant-intents-and-documents.md AC-3). Rows go with their module (cascade).
public sealed class DocumentFileRepository(IDbConnectionFactory db)
{
    public sealed record StoredFile(int ModuleId, string FileName, string ContentType, long SizeBytes, string Sha256, byte[] Content);

    /// Inserts or replaces the file of one module + file name.
    public async Task SaveAsync(int moduleId, string fileName, string contentType, byte[] content)
    {
        var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)).ToLowerInvariant();
        using var c = await db.OpenAsync();
        using var tx = c.BeginTransaction();
        await c.ExecuteAsync("DELETE FROM dbo.ModuleDocumentFiles WHERE ModuleId=@moduleId AND FileName=@fileName", new { moduleId, fileName }, tx);
        await c.ExecuteAsync(
            "INSERT INTO dbo.ModuleDocumentFiles(ModuleId,FileName,ContentType,SizeBytes,Sha256,Content) VALUES(@moduleId,@fileName,@contentType,@size,@sha,@content)",
            new { moduleId, fileName, contentType, size = (long)content.Length, sha, content }, tx);
        tx.Commit();
    }

    public async Task<StoredFile?> GetAsync(int moduleId, string fileName)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<StoredFile>(
            "SELECT ModuleId, FileName, ContentType, SizeBytes, Sha256, Content FROM dbo.ModuleDocumentFiles WHERE ModuleId=@moduleId AND FileName=@fileName",
            new { moduleId, fileName });
    }

    /// File name + size of every stored file of a project (no content), keyed by module and file name.
    public async Task<Dictionary<(int ModuleId, string FileName), long>> ListAsync(int projectId)
    {
        using var c = db.Create();
        var rows = await c.QueryAsync<(int ModuleId, string FileName, long SizeBytes)>(
            "SELECT f.ModuleId, f.FileName, f.SizeBytes FROM dbo.ModuleDocumentFiles f JOIN dbo.ProjectModules m ON m.ModuleId=f.ModuleId WHERE m.ProjectId=@projectId",
            new { projectId });
        return rows.ToDictionary(r => (r.ModuleId, r.FileName.ToLowerInvariant()), r => r.SizeBytes);
    }

    public async Task<List<(int ModuleId, string FileName)>> ListProjectFilesAsync(int projectId)
    {
        using var c = db.Create();
        return (await c.QueryAsync<(int ModuleId, string FileName)>(
            "SELECT f.ModuleId, f.FileName FROM dbo.ModuleDocumentFiles f JOIN dbo.ProjectModules m ON m.ModuleId=f.ModuleId WHERE m.ProjectId=@projectId ORDER BY f.ModuleId, f.FileName",
            new { projectId })).ToList();
    }

    public async Task<List<string>> ListModuleFilesAsync(int moduleId)
    {
        using var c = db.Create();
        return (await c.QueryAsync<string>(
            "SELECT FileName FROM dbo.ModuleDocumentFiles WHERE ModuleId=@moduleId ORDER BY FileName",
            new { moduleId })).ToList();
    }

    public static string ContentTypeFor(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".md" => "text/markdown",
        _ => "text/plain"
    };
}
