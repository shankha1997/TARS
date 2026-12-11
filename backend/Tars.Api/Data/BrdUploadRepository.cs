using System.Text.Json;
using Dapper;
using Tars.Api.Models;

namespace Tars.Api.Data;

/// BRD/PRD upload log: one row per upload attempt (spec docs/sdd/specs/brd-upload-log.md).
public sealed class BrdUploadRepository(IDbConnectionFactory db)
{
    public const string Indexed = "Indexed";
    public const string Failed = "Failed";

    public async Task AddIndexedAsync(BrdUploadResultDto r, long fileSizeBytes)
    {
        using var c = db.Create();
        await c.ExecuteAsync(@"
            INSERT INTO dbo.BrdUploads (ModuleId, FileName, FileSizeBytes, Status, PageCount, OcrPages, SkippedPages, ChunkCount, EmbeddingMode, WarningsJson)
            VALUES (@ModuleId, @FileName, @fileSizeBytes, @status, @PageCount, @OcrPages, @SkippedPages, @ChunkCount, @EmbeddingMode, @warnings)",
            new { r.ModuleId, FileName = Cut(r.FileName, 255), fileSizeBytes, status = Indexed, r.PageCount, r.OcrPages, r.SkippedPages, r.ChunkCount, r.EmbeddingMode,
                  warnings = r.Warnings.Count > 0 ? JsonSerializer.Serialize(r.Warnings) : null });
    }

    public async Task AddFailedAsync(int moduleId, string fileName, long fileSizeBytes, string error)
    {
        using var c = db.Create();
        await c.ExecuteAsync(@"
            INSERT INTO dbo.BrdUploads (ModuleId, FileName, FileSizeBytes, Status, Error)
            VALUES (@moduleId, @fileName, @fileSizeBytes, @status, @error)",
            new { moduleId, fileName = Cut(fileName, 255), fileSizeBytes, status = Failed, error = Cut(error, 500) });
    }

    /// Newest first. A module holds several documents, so "current" is per file: IsCurrent = the latest Indexed upload of
    /// that file in its module while the file's chunks are in use; IsReplaced = a newer Indexed upload of the same file exists.
    /// Neither = the document was removed (spec knowledge-accuracy.md AC-4).
    public async Task<List<BrdUploadLogDto>> ListAsync(int projectId, int? moduleId)
    {
        using var c = db.Create();
        var rows = (await c.QueryAsync<BrdUploadLogDto>(@"
            SELECT u.UploadId, u.ModuleId, m.ModuleName, u.FileName, u.FileSizeBytes, u.Status, u.Error, u.PageCount, u.OcrPages,
                   u.SkippedPages, u.ChunkCount, u.EmbeddingMode, u.WarningsJson, u.UploadedAt,
                   CAST(CASE WHEN u.Status = N'Indexed' AND latest.UploadId = u.UploadId
                             AND EXISTS (SELECT 1 FROM dbo.ModuleDocChunks d WHERE d.ModuleId = u.ModuleId AND d.DocumentName = u.FileName)
                             THEN 1 ELSE 0 END AS BIT) AS IsCurrent,
                   CAST(CASE WHEN u.Status = N'Indexed' AND latest.UploadId <> u.UploadId THEN 1 ELSE 0 END AS BIT) AS IsReplaced
            FROM dbo.BrdUploads u JOIN dbo.ProjectModules m ON m.ModuleId = u.ModuleId
            OUTER APPLY (SELECT TOP 1 x.UploadId FROM dbo.BrdUploads x
                         WHERE x.ModuleId = u.ModuleId AND x.FileName = u.FileName AND x.Status = N'Indexed'
                         ORDER BY x.UploadedAt DESC, x.UploadId DESC) latest
            WHERE m.ProjectId = @projectId AND (@moduleId IS NULL OR u.ModuleId = @moduleId)
            ORDER BY u.UploadedAt DESC, u.UploadId DESC", new { projectId, moduleId })).ToList();
        foreach (var r in rows)
        {
            if (string.IsNullOrEmpty(r.WarningsJson)) continue;
            try { r.Warnings = JsonSerializer.Deserialize<List<string>>(r.WarningsJson) ?? new(); } catch { r.Warnings = new(); }
        }
        return rows;
    }

    private static string Cut(string s, int n) => s.Length <= n ? s : s[..n];
}
