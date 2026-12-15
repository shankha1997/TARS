using System.Security.Cryptography;
using Dapper;
using Tars.Application.Common;
using Tars.Application.Interfaces.Repositories;
using Tars.Domain.Entities;
using Tars.Infrastructure.External.Supabase;

namespace Tars.Infrastructure.Persistence;

public sealed class DocumentFileRepository(IDbConnectionFactory db, ISupabaseStorageService storage) : IDocumentFileRepository
{
    public async Task SaveAsync(int moduleId, string fileName, string contentType, byte[] content)
    {
        using var conn = await db.OpenAsync();
        var projectId = await conn.ExecuteScalarAsync<int?>(
            "SELECT project_id FROM public.project_modules WHERE module_id = @ModuleId;",
            new { ModuleId = moduleId });

        if (projectId is not int pid)
            throw new InvalidOperationException($"Module {moduleId} was not found.");

        var sha = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        var bucket = storage.FilesBucket;
        var path = SupabaseStorageService.BuildDocumentObjectPath(pid, moduleId, fileName);

        var oldObj = await conn.QuerySingleOrDefaultAsync<(string Bucket, string Path)?>(
            "SELECT storage_bucket AS \"Bucket\", storage_path AS \"Path\" FROM public.module_document_files WHERE module_id = @ModuleId AND file_name = @FileName;",
            new { ModuleId = moduleId, FileName = fileName });

        await storage.UploadAsync(bucket, path, content, contentType);

        const string sql = """
            INSERT INTO public.module_document_files
                (module_id, file_name, content_type, size_bytes, sha256, storage_bucket, storage_path, uploaded_at)
            VALUES
                (@ModuleId, @FileName, @ContentType, @SizeBytes, @Sha256, @StorageBucket, @StoragePath, now())
            ON CONFLICT (module_id, file_name) DO UPDATE
            SET content_type   = EXCLUDED.content_type,
                size_bytes     = EXCLUDED.size_bytes,
                sha256         = EXCLUDED.sha256,
                storage_bucket = EXCLUDED.storage_bucket,
                storage_path   = EXCLUDED.storage_path,
                uploaded_at    = now();
            """;

        await conn.ExecuteAsync(sql, new
        {
            ModuleId = moduleId,
            FileName = fileName,
            ContentType = contentType,
            SizeBytes = (long)content.Length,
            Sha256 = sha,
            StorageBucket = bucket,
            StoragePath = path
        });

        if (oldObj is { } old && (!string.Equals(old.Bucket, bucket, StringComparison.Ordinal) || !string.Equals(old.Path, path, StringComparison.Ordinal)))
            await storage.DeleteObjectsAsync([old]);
    }

    public async Task<StoredDocumentFile?> GetAsync(int moduleId, string fileName)
    {
        const string sql = """
            SELECT module_id AS "ModuleId",
                   file_name AS "FileName",
                   content_type AS "ContentType",
                   size_bytes AS "SizeBytes",
                   sha256 AS "Sha256",
                   storage_bucket AS "StorageBucket",
                   storage_path AS "StoragePath"
            FROM public.module_document_files
            WHERE module_id = @ModuleId AND file_name = @FileName;
            """;

        using var conn = await db.OpenAsync();
        var meta = await conn.QuerySingleOrDefaultAsync<FileMetaRow>(sql, new { ModuleId = moduleId, FileName = fileName });
        if (meta is null) return null;

        var bytes = await storage.DownloadAsync(meta.StorageBucket, meta.StoragePath);
        if (bytes is null) return null;

        return new StoredDocumentFile(meta.ModuleId, meta.FileName, meta.ContentType, meta.SizeBytes, meta.Sha256, bytes);
    }

    public async Task<Dictionary<(int ModuleId, string FileName), long>> ListAsync(int projectId)
    {
        const string sql = """
            SELECT f.module_id AS "ModuleId",
                   f.file_name AS "FileName",
                   f.size_bytes AS "SizeBytes"
            FROM public.module_document_files f
            JOIN public.project_modules m ON m.module_id = f.module_id
            WHERE m.project_id = @ProjectId
            ORDER BY f.module_id, f.file_name;
            """;

        using var conn = await db.OpenAsync();
        var rows = await conn.QueryAsync<(int ModuleId, string FileName, long SizeBytes)>(sql, new { ProjectId = projectId });
        return rows.ToDictionary(r => (r.ModuleId, r.FileName.ToLowerInvariant()), r => r.SizeBytes);
    }

    public async Task<List<(int ModuleId, string FileName)>> ListProjectFilesAsync(int projectId)
    {
        const string sql = """
            SELECT f.module_id AS "ModuleId",
                   f.file_name AS "FileName"
            FROM public.module_document_files f
            JOIN public.project_modules m ON m.module_id = f.module_id
            WHERE m.project_id = @ProjectId
            ORDER BY f.module_id, f.file_name;
            """;

        using var conn = await db.OpenAsync();
        return (await conn.QueryAsync<(int ModuleId, string FileName)>(sql, new { ProjectId = projectId })).ToList();
    }

    public async Task<List<string>> ListModuleFilesAsync(int moduleId)
    {
        const string sql = """
            SELECT file_name
            FROM public.module_document_files
            WHERE module_id = @ModuleId
            ORDER BY file_name;
            """;

        using var conn = await db.OpenAsync();
        return (await conn.QueryAsync<string>(sql, new { ModuleId = moduleId })).ToList();
    }

    public static string ContentTypeFor(string fileName) => DocumentHelper.ContentTypeFor(fileName);

    private sealed class FileMetaRow
    {
        public int ModuleId { get; set; }
        public string FileName { get; set; } = "";
        public string ContentType { get; set; } = "";
        public long SizeBytes { get; set; }
        public string Sha256 { get; set; } = "";
        public string StorageBucket { get; set; } = "";
        public string StoragePath { get; set; } = "";
    }
}
