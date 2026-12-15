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
        const string sql = """
            INSERT INTO public.brd_uploads
                (module_id, file_name, file_size_bytes, status, page_count, ocr_pages, skipped_pages, chunk_count, embedding_mode, warnings_json)
            VALUES
                (@ModuleId, @FileName, @FileSizeBytes, 'Indexed', @PageCount, @OcrPages, @SkippedPages, @ChunkCount, @EmbeddingMode, @WarningsJson);
            """;

        using var c = await db.OpenAsync();
        await c.ExecuteAsync(sql, new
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
        });
    }

    public async Task AddFailedAsync(int moduleId, string fileName, long fileSizeBytes, string error)
    {
        const string sql = """
            INSERT INTO public.brd_uploads
                (module_id, file_name, file_size_bytes, status, error)
            VALUES
                (@ModuleId, @FileName, @FileSizeBytes, 'Failed', @Error);
            """;

        using var c = await db.OpenAsync();
        await c.ExecuteAsync(sql, new
        {
            ModuleId = moduleId,
            FileName = Cut(fileName, 255),
            FileSizeBytes = fileSizeBytes,
            Error = Cut(error, 500)
        });
    }

    public async Task<List<BrdUploadLogDto>> ListAsync(int projectId, int? moduleId)
    {
        const string sql = """
            SELECT u.upload_id AS "UploadId",
                   u.module_id AS "ModuleId",
                   m.module_name AS "ModuleName",
                   u.file_name AS "FileName",
                   u.file_size_bytes AS "FileSizeBytes",
                   u.status AS "Status",
                   u.error AS "Error",
                   u.page_count AS "PageCount",
                   u.ocr_pages AS "OcrPages",
                   u.skipped_pages AS "SkippedPages",
                   u.chunk_count AS "ChunkCount",
                   u.embedding_mode AS "EmbeddingMode",
                   u.warnings_json AS "WarningsJson",
                   u.uploaded_at AS "UploadedAt",
                   (u.status = 'Indexed' AND latest.upload_id = u.upload_id
                    AND EXISTS (SELECT 1 FROM public.module_doc_chunks d WHERE d.module_id = u.module_id AND d.document_name = u.file_name)) AS "IsCurrent",
                   (u.status = 'Indexed' AND latest.upload_id IS NOT NULL AND latest.upload_id <> u.upload_id) AS "IsReplaced"
            FROM public.brd_uploads u
            JOIN public.project_modules m ON m.module_id = u.module_id
            LEFT JOIN LATERAL (
                SELECT x.upload_id
                FROM public.brd_uploads x
                WHERE x.module_id = u.module_id
                  AND x.file_name = u.file_name
                  AND x.status = 'Indexed'
                ORDER BY x.uploaded_at DESC, x.upload_id DESC
                LIMIT 1
            ) latest ON true
            WHERE m.project_id = @ProjectId
              AND (@ModuleId::int IS NULL OR u.module_id = @ModuleId)
            ORDER BY u.uploaded_at DESC, u.upload_id DESC;
            """;

        using var c = await db.OpenAsync();
        var rows = (await c.QueryAsync<BrdUploadLogDto>(sql, new { ProjectId = projectId, ModuleId = moduleId })).ToList();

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
