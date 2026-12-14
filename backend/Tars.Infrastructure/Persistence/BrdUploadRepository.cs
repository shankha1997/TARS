using System.Data;
using System.Text.Json;
using Dapper;
using Tars.Application.DTOs.Documents;
using Tars.Application.Interfaces.Repositories;

namespace Tars.Infrastructure.Persistence;

public sealed class BrdUploadRepository(IDbConnectionFactory db) : IBrdUploadRepository
{
    public const string Indexed = "Indexed";
    public const string Failed = "Failed";

    public async Task AddIndexedAsync(BrdUploadResultDto r, long fileSizeBytes)
    {
        using var c = db.Create();
        await c.ExecuteAsync(
            "dbo.usp_BrdUploads_AddIndexed",
            new
            {
                r.ModuleId,
                FileName = Cut(r.FileName, 255),
                FileSizeBytes = fileSizeBytes,
                r.PageCount,
                r.OcrPages,
                r.SkippedPages,
                r.ChunkCount,
                r.EmbeddingMode,
                WarningsJson = r.Warnings.Count > 0 ? JsonSerializer.Serialize(r.Warnings) : null
            },
            commandType: CommandType.StoredProcedure);
    }

    public async Task AddFailedAsync(int moduleId, string fileName, long fileSizeBytes, string error)
    {
        using var c = db.Create();
        await c.ExecuteAsync(
            "dbo.usp_BrdUploads_AddFailed",
            new
            {
                ModuleId = moduleId,
                FileName = Cut(fileName, 255),
                FileSizeBytes = fileSizeBytes,
                Error = Cut(error, 500)
            },
            commandType: CommandType.StoredProcedure);
    }

    public async Task<List<BrdUploadLogDto>> ListAsync(int projectId, int? moduleId)
    {
        using var c = db.Create();
        var rows = (await c.QueryAsync<BrdUploadLogDto>(
            "dbo.usp_BrdUploads_ListByProject",
            new { ProjectId = projectId, ModuleId = moduleId },
            commandType: CommandType.StoredProcedure)).ToList();

        foreach (var r in rows)
        {
            if (string.IsNullOrEmpty(r.WarningsJson)) continue;
            try { r.Warnings = JsonSerializer.Deserialize<List<string>>(r.WarningsJson) ?? new(); }
            catch { r.Warnings = new(); }
        }
        return rows;
    }

    private static string Cut(string s, int n) => s.Length <= n ? s : s[..n];
}
