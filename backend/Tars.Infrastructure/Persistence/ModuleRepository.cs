using System.Text.RegularExpressions;
using Dapper;
using Npgsql;
using Tars.Application.DTOs.Documents;
using Tars.Application.Interfaces.Repositories;
using Tars.Domain.Entities;
using Tars.Infrastructure.External.Supabase;

namespace Tars.Infrastructure.Persistence;

public sealed class ModuleRepository(IDbConnectionFactory db, ISupabaseStorageService storage) : IModuleRepository
{
    public async Task<List<ProjectModule>> GetByProjectAsync(int projectId)
    {
        const string sql = """
            SELECT m.module_id AS "ModuleId",
                   m.project_id AS "ProjectId",
                   m.module_name AS "ModuleName",
                   m.description AS "Description",
                   m.tags AS "Tags",
                   m.route_pattern AS "RoutePattern",
                   m.brd_file_name AS "BrdFileName",
                   m.chunk_count AS "ChunkCount",
                   m.brd_page_count AS "BrdPageCount",
                   m.brd_ocr_pages AS "BrdOcrPages",
                   m.uploaded_at AS "UploadedAt",
                   (SELECT COUNT(*)::int FROM public.module_doc_images i WHERE i.module_id = m.module_id) AS "ImageCount"
            FROM public.project_modules m
            WHERE m.project_id = @ProjectId
            ORDER BY m.module_name;
            """;

        using var c = await db.OpenAsync();
        return (await c.QueryAsync<ProjectModule>(sql, new { ProjectId = projectId })).ToList();
    }

    public async Task<ProjectModule?> GetAsync(int moduleId)
    {
        const string sql = """
            SELECT m.module_id AS "ModuleId",
                   m.project_id AS "ProjectId",
                   m.module_name AS "ModuleName",
                   m.description AS "Description",
                   m.tags AS "Tags",
                   m.route_pattern AS "RoutePattern",
                   m.brd_file_name AS "BrdFileName",
                   m.chunk_count AS "ChunkCount",
                   m.brd_page_count AS "BrdPageCount",
                   m.brd_ocr_pages AS "BrdOcrPages",
                   m.uploaded_at AS "UploadedAt",
                   (SELECT COUNT(*)::int FROM public.module_doc_images i WHERE i.module_id = m.module_id) AS "ImageCount"
            FROM public.project_modules m
            WHERE m.module_id = @ModuleId;
            """;

        using var c = await db.OpenAsync();
        return await c.QuerySingleOrDefaultAsync<ProjectModule>(sql, new { ModuleId = moduleId });
    }

    public async Task<int> CreateAsync(int projectId, string moduleName, string? description, string? tags, string? routePattern)
    {
        const string sql = """
            INSERT INTO public.project_modules (project_id, module_name, description, tags, route_pattern)
            VALUES (@ProjectId, @ModuleName, @Description, @Tags, @RoutePattern)
            RETURNING module_id;
            """;

        using var c = await db.OpenAsync();
        return await c.ExecuteScalarAsync<int>(sql, new
        {
            ProjectId = projectId,
            ModuleName = moduleName,
            Description = description,
            Tags = tags,
            RoutePattern = routePattern
        });
    }

    public async Task<bool> UpdateAsync(int projectId, int moduleId, string moduleName, string? description, string? tags, string? routePattern)
    {
        const string sql = """
            UPDATE public.project_modules
            SET module_name   = @ModuleName,
                description   = @Description,
                tags          = @Tags,
                route_pattern = @RoutePattern
            WHERE module_id = @ModuleId AND project_id = @ProjectId;
            """;

        using var c = await db.OpenAsync();
        var affected = await c.ExecuteAsync(sql, new
        {
            ProjectId = projectId,
            ModuleId = moduleId,
            ModuleName = moduleName,
            Description = description,
            Tags = tags,
            RoutePattern = routePattern
        });
        return affected > 0;
    }

    public async Task<bool> DeleteAsync(int projectId, int moduleId)
    {
        const string collectSql = """
            SELECT storage_bucket AS "Bucket", storage_path AS "Path"
            FROM public.module_document_files
            WHERE module_id = @ModuleId
            UNION ALL
            SELECT storage_bucket AS "Bucket", storage_path AS "Path"
            FROM public.module_doc_images
            WHERE module_id = @ModuleId;
            """;

        using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        var objects = (await conn.QueryAsync<(string Bucket, string Path)>(collectSql, new { ModuleId = moduleId }, tx)).ToList();
        await conn.ExecuteAsync("UPDATE public.chat_sessions SET module_id = NULL WHERE module_id = @ModuleId;", new { ModuleId = moduleId }, tx);
        var affected = await conn.ExecuteAsync("DELETE FROM public.project_modules WHERE module_id = @ModuleId AND project_id = @ProjectId;", new { ModuleId = moduleId, ProjectId = projectId }, tx);

        await tx.CommitAsync();

        if (affected > 0 && objects.Count > 0)
            await storage.DeleteObjectsAsync(objects);

        return affected > 0;
    }

    public async Task<int> GetOrCreateDefaultModuleIdAsync(int projectId)
    {
        using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await conn.ExecuteAsync("SELECT project_id FROM public.projects WHERE project_id = @ProjectId FOR UPDATE;", new { ProjectId = projectId }, tx);
        var existing = await conn.QuerySingleOrDefaultAsync<int?>(
            "SELECT module_id FROM public.project_modules WHERE project_id = @ProjectId ORDER BY module_id LIMIT 1;",
            new { ProjectId = projectId },
            tx);

        if (existing is int modId)
        {
            await tx.CommitAsync();
            return modId;
        }

        var created = await conn.ExecuteScalarAsync<int>(
            "INSERT INTO public.project_modules (project_id, module_name, description) VALUES (@ProjectId, 'Project Knowledge', 'Default project document library') RETURNING module_id;",
            new { ProjectId = projectId },
            tx);

        await tx.CommitAsync();
        return created;
    }

    public async Task<List<int>> FindProjectDocumentModuleIdsAsync(int projectId, string fileName)
    {
        const string sql = """
            SELECT DISTINCT m.module_id
            FROM public.project_modules m
            WHERE m.project_id = @ProjectId
              AND (
                   EXISTS (SELECT 1 FROM public.module_doc_chunks d WHERE d.module_id = m.module_id AND d.document_name = @FileName)
                OR EXISTS (SELECT 1 FROM public.module_doc_images i WHERE i.module_id = m.module_id AND i.document_name = @FileName)
                OR EXISTS (SELECT 1 FROM public.module_document_files f WHERE f.module_id = m.module_id AND f.file_name = @FileName)
              );
            """;

        using var c = await db.OpenAsync();
        return (await c.QueryAsync<int>(sql, new { ProjectId = projectId, FileName = fileName })).ToList();
    }

    public async Task<List<string>> GetMatchingDocumentNamesAsync(int moduleId, string fileName)
    {
        const string sql = """
            SELECT DISTINCT document_name
            FROM public.module_doc_chunks
            WHERE module_id = @ModuleId
              AND document_name = @FileName
              AND document_name IS NOT NULL;
            """;

        using var c = await db.OpenAsync();
        return (await c.QueryAsync<string>(sql, new { ModuleId = moduleId, FileName = fileName })).ToList();
    }

    public async Task<bool> RemoveDocumentAsync(int moduleId, string fileName)
    {
        using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        var (deletedChunks, objects) = await RemoveModuleDocumentOnTxAsync(conn, tx, moduleId, fileName);
        await tx.CommitAsync();

        if (objects.Count > 0)
            await storage.DeleteObjectsAsync(objects);

        return deletedChunks > 0;
    }

    public async Task<bool> RemoveProjectDocumentAsync(int projectId, string fileName)
    {
        using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        const string findSql = """
            SELECT DISTINCT m.module_id
            FROM public.project_modules m
            WHERE m.project_id = @ProjectId
              AND (
                   EXISTS (SELECT 1 FROM public.module_doc_chunks d WHERE d.module_id = m.module_id AND d.document_name = @FileName)
                OR EXISTS (SELECT 1 FROM public.module_doc_images i WHERE i.module_id = m.module_id AND i.document_name = @FileName)
                OR EXISTS (SELECT 1 FROM public.module_document_files f WHERE f.module_id = m.module_id AND f.file_name = @FileName)
              );
            """;

        var moduleIds = (await conn.QueryAsync<int>(findSql, new { ProjectId = projectId, FileName = fileName }, tx)).ToList();
        var anyRemoved = false;
        var allObjects = new List<(string Bucket, string Path)>();

        foreach (var mid in moduleIds)
        {
            var (deletedChunks, objects) = await RemoveModuleDocumentOnTxAsync(conn, tx, mid, fileName);
            if (deletedChunks > 0 || objects.Count > 0) anyRemoved = true;
            allObjects.AddRange(objects);
        }

        await tx.CommitAsync();

        if (allObjects.Count > 0)
            await storage.DeleteObjectsAsync(allObjects);

        return anyRemoved;
    }

    private static async Task<(int DeletedChunks, List<(string Bucket, string Path)> Objects)> RemoveModuleDocumentOnTxAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, int moduleId, string fileName)
    {
        await conn.ExecuteAsync("SELECT module_id FROM public.project_modules WHERE module_id = @ModuleId FOR UPDATE;", new { ModuleId = moduleId }, tx);

        var deletedChunks = await conn.ExecuteAsync(
            "DELETE FROM public.module_doc_chunks WHERE module_id = @ModuleId AND document_name = @FileName;",
            new { ModuleId = moduleId, FileName = fileName },
            tx);

        var imgObjects = (await conn.QueryAsync<(string Bucket, string Path)>(
            "DELETE FROM public.module_doc_images WHERE module_id = @ModuleId AND document_name = @FileName RETURNING storage_bucket AS \"Bucket\", storage_path AS \"Path\";",
            new { ModuleId = moduleId, FileName = fileName },
            tx)).ToList();

        var fileObjects = (await conn.QueryAsync<(string Bucket, string Path)>(
            "DELETE FROM public.module_document_files WHERE module_id = @ModuleId AND file_name = @FileName RETURNING storage_bucket AS \"Bucket\", storage_path AS \"Path\";",
            new { ModuleId = moduleId, FileName = fileName },
            tx)).ToList();

        if (deletedChunks > 0)
            await RefreshModuleSummaryOnTxAsync(conn, tx, moduleId);

        imgObjects.AddRange(fileObjects);
        return (deletedChunks, imgObjects);
    }

    public async Task<List<ModuleDocChunk>> ReplaceDocumentAsync(
        int moduleId,
        string fileName,
        IReadOnlyList<ModuleDocChunk> chunks,
        int pageCount,
        int ocrPages)
    {
        using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var result = await ReplaceChunksOnTransactionAsync(conn, tx, moduleId, fileName, chunks, pageCount, ocrPages);
        await tx.CommitAsync();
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
        await using var tx = await conn.BeginTransactionAsync();

        var projectId = await conn.ExecuteScalarAsync<int?>(
            "SELECT project_id FROM public.project_modules WHERE module_id = @ModuleId FOR UPDATE;",
            new { ModuleId = moduleId },
            tx) ?? throw new InvalidOperationException($"Module {moduleId} was not found.");

        var (savedImages, staleObjects, uploadedObjects) =
            await DocumentImageRepository.ReplaceOnTransactionAsync(conn, tx, storage, projectId, moduleId, fileName, images);

        try
        {
            var chunks = chunkBuilder(savedImages);
            var savedChunks = await ReplaceChunksOnTransactionAsync(conn, tx, moduleId, fileName, chunks, pageCount, ocrPages);
            await tx.CommitAsync();

            if (staleObjects.Count > 0)
                await storage.DeleteObjectsAsync(staleObjects);

            return (savedChunks, savedImages);
        }
        catch
        {
            await storage.DeleteObjectsAsync(uploadedObjects);
            throw;
        }
    }

    private static async Task<List<ModuleDocChunk>> ReplaceChunksOnTransactionAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        int moduleId,
        string fileName,
        IReadOnlyList<ModuleDocChunk> chunks,
        int pageCount,
        int ocrPages)
    {
        await conn.ExecuteAsync(
            "SELECT module_id FROM public.project_modules WHERE module_id = @ModuleId FOR UPDATE;",
            new { ModuleId = moduleId },
            tx);

        await conn.ExecuteAsync(
            "DELETE FROM public.module_doc_chunks WHERE module_id = @ModuleId AND document_name = @FileName;",
            new { ModuleId = moduleId, FileName = fileName },
            tx);

        var idRows = new List<(int ChunkId, int ChunkIndex)>(chunks.Count);
        if (chunks.Count > 0)
        {
            const string insertSql = """
                INSERT INTO public.module_doc_chunks
                    (module_id, chunk_index, section_title, chunk_text, start_page, end_page, document_name, image_ids_json)
                SELECT @ModuleId, u.chunk_index, u.section_title, u.chunk_text, u.start_page, u.end_page, @FileName, u.image_ids_json
                FROM UNNEST(@ChunkIndices, @SectionTitles, @ChunkTexts, @StartPages, @EndPages, @ImageIdsJsons)
                    AS u(chunk_index, section_title, chunk_text, start_page, end_page, image_ids_json)
                ORDER BY u.chunk_index
                RETURNING chunk_id AS "ChunkId", chunk_index AS "ChunkIndex";
                """;

            idRows = (await conn.QueryAsync<(int ChunkId, int ChunkIndex)>(insertSql, new
            {
                ModuleId = moduleId,
                FileName = fileName,
                ChunkIndices = chunks.Select(c => c.ChunkIndex).ToArray(),
                SectionTitles = chunks.Select(c => CutNullable(c.SectionTitle, 255)).ToArray(),
                ChunkTexts = chunks.Select(c => c.ChunkText).ToArray(),
                StartPages = chunks.Select(c => c.StartPage).ToArray(),
                EndPages = chunks.Select(c => c.EndPage).ToArray(),
                ImageIdsJsons = chunks.Select(c => CutNullable(c.ImageIdsJson, 500)).ToArray()
            }, tx)).ToList();
        }

        await RefreshModuleSummaryOnTxAsync(conn, tx, moduleId, fileName, chunks.Count, pageCount, ocrPages);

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

    private static async Task RefreshModuleSummaryOnTxAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        int moduleId,
        string? newFileName = null,
        int newChunkCount = 0,
        int newPageCount = 0,
        int newOcrPages = 0)
    {
        const string summarySql = """
            WITH other_docs AS (
                SELECT d.document_name AS file_name,
                       COUNT(*)::int AS chunk_count,
                       u.page_count,
                       u.ocr_pages,
                       u.uploaded_at
                FROM public.module_doc_chunks d
                LEFT JOIN LATERAL (
                    SELECT b.page_count, b.ocr_pages, b.uploaded_at
                    FROM public.brd_uploads b
                    WHERE b.module_id = d.module_id
                      AND b.file_name = d.document_name
                      AND b.status = 'Indexed'
                    ORDER BY b.uploaded_at DESC, b.upload_id DESC
                    LIMIT 1
                ) u ON true
                WHERE d.module_id = @ModuleId
                  AND (@NewFileName::text IS NULL OR d.document_name IS DISTINCT FROM @NewFileName)
                GROUP BY d.document_name, u.page_count, u.ocr_pages, u.uploaded_at
            ),
            all_docs AS (
                SELECT file_name, chunk_count, page_count, ocr_pages, uploaded_at FROM other_docs
                UNION ALL
                SELECT @NewFileName, @NewChunkCount, @NewPageCount, @NewOcrPages, now()
                WHERE @NewFileName::text IS NOT NULL
            )
            UPDATE public.project_modules m
            SET brd_file_name  = (SELECT a.file_name FROM all_docs a ORDER BY a.uploaded_at DESC NULLS LAST LIMIT 1),
                chunk_count    = COALESCE((SELECT SUM(a.chunk_count)::int FROM all_docs a), 0),
                uploaded_at    = (SELECT a.uploaded_at FROM all_docs a ORDER BY a.uploaded_at DESC NULLS LAST LIMIT 1),
                brd_page_count = (SELECT CASE WHEN COUNT(a.page_count) > 0 THEN SUM(COALESCE(a.page_count, 0))::int ELSE NULL END FROM all_docs a),
                brd_ocr_pages  = (SELECT CASE WHEN COUNT(a.ocr_pages)  > 0 THEN SUM(COALESCE(a.ocr_pages, 0))::int  ELSE NULL END FROM all_docs a)
            WHERE m.module_id = @ModuleId;
            """;

        await conn.ExecuteAsync(summarySql, new
        {
            ModuleId = moduleId,
            NewFileName = newFileName,
            NewChunkCount = newChunkCount,
            NewPageCount = newPageCount,
            NewOcrPages = newOcrPages
        }, tx);
    }

    public async Task<List<ModuleDocumentDto>> GetDocumentsAsync(int projectId)
    {
        const string sql = """
            WITH g AS (
                SELECT d.module_id,
                       d.document_name AS file_name,
                       COUNT(*)::int AS chunk_count,
                       MIN(d.chunk_id) AS first_chunk
                FROM public.module_doc_chunks d
                JOIN public.project_modules m ON m.module_id = d.module_id
                WHERE m.project_id = @ProjectId
                GROUP BY d.module_id, d.document_name
            )
            SELECT g.module_id AS "ModuleId",
                   g.file_name AS "FileName",
                   g.chunk_count AS "ChunkCount",
                   (SELECT COUNT(*)::int
                    FROM public.module_doc_images i
                    WHERE i.module_id = g.module_id AND i.document_name = g.file_name) AS "ImageCount",
                   u.page_count AS "PageCount",
                   u.ocr_pages AS "OcrPages",
                   u.embedding_mode AS "EmbeddingMode",
                   u.uploaded_at AS "UploadedAt"
            FROM g
            LEFT JOIN LATERAL (
                SELECT b.page_count, b.ocr_pages, b.embedding_mode, b.uploaded_at
                FROM public.brd_uploads b
                WHERE b.module_id = g.module_id
                  AND b.file_name = g.file_name
                  AND b.status = 'Indexed'
                ORDER BY b.uploaded_at DESC, b.upload_id DESC
                LIMIT 1
            ) u ON true
            ORDER BY g.module_id, g.first_chunk;
            """;

        using var c = await db.OpenAsync();
        return (await c.QueryAsync<ModuleDocumentDto>(sql, new { ProjectId = projectId })).ToList();
    }

    public async Task<List<ModuleDocChunk>> GetChunksAsync(int moduleId)
    {
        const string sql = """
            SELECT chunk_id AS "ChunkId",
                   module_id AS "ModuleId",
                   chunk_index AS "ChunkIndex",
                   section_title AS "SectionTitle",
                   chunk_text AS "ChunkText",
                   start_page AS "StartPage",
                   end_page AS "EndPage",
                   document_name AS "DocumentName",
                   image_ids_json AS "ImageIdsJson"
            FROM public.module_doc_chunks
            WHERE module_id = @ModuleId
            ORDER BY document_name, chunk_index;
            """;

        using var c = await db.OpenAsync();
        return (await c.QueryAsync<ModuleDocChunk>(sql, new { ModuleId = moduleId })).ToList();
    }

    public Task<List<ModuleDocChunk>> GetChunkSummariesAsync(int moduleId) => GetChunksAsync(moduleId);

    public async Task<List<ProjectChunk>> GetProjectChunksAsync(int projectId, int? moduleId = null)
    {
        const string sql = """
            SELECT d.chunk_id AS "ChunkId",
                   d.module_id AS "ModuleId",
                   m.module_name AS "ModuleName",
                   d.chunk_index AS "ChunkIndex",
                   d.section_title AS "SectionTitle",
                   d.chunk_text AS "ChunkText",
                   d.start_page AS "StartPage",
                   d.end_page AS "EndPage",
                   d.document_name AS "DocumentName",
                   d.image_ids_json AS "ImageIdsJson"
            FROM public.module_doc_chunks d
            JOIN public.project_modules m ON m.module_id = d.module_id
            WHERE m.project_id = @ProjectId
              AND (@ModuleId::int IS NULL OR d.module_id = @ModuleId)
            ORDER BY d.module_id, d.document_name, d.chunk_index;
            """;

        using var c = await db.OpenAsync();
        return (await c.QueryAsync<ProjectChunk>(sql, new { ProjectId = projectId, ModuleId = moduleId })).ToList();
    }

    public async Task<List<ProjectChunk>> GetProjectChunksFilteredAsync(int projectId, string? documentName = null)
    {
        var docFilter = string.IsNullOrWhiteSpace(documentName) ? null : documentName.Trim();
        const string sql = """
            SELECT d.chunk_id AS "ChunkId",
                   d.module_id AS "ModuleId",
                   m.module_name AS "ModuleName",
                   d.chunk_index AS "ChunkIndex",
                   d.section_title AS "SectionTitle",
                   d.chunk_text AS "ChunkText",
                   d.start_page AS "StartPage",
                   d.end_page AS "EndPage",
                   d.document_name AS "DocumentName",
                   d.image_ids_json AS "ImageIdsJson"
            FROM public.module_doc_chunks d
            JOIN public.project_modules m ON m.module_id = d.module_id
            WHERE m.project_id = @ProjectId
              AND (@DocumentName::text IS NULL OR d.document_name = @DocumentName)
            ORDER BY d.document_name, d.chunk_index;
            """;

        using var c = await db.OpenAsync();
        return (await c.QueryAsync<ProjectChunk>(sql, new { ProjectId = projectId, DocumentName = docFilter })).ToList();
    }

    public async Task<List<ProjectChunk>> GetChunksByIdsAsync(IEnumerable<int> chunkIds)
    {
        var ids = chunkIds.Distinct().ToArray();
        if (ids.Length == 0) return [];

        const string sql = """
            SELECT d.chunk_id AS "ChunkId",
                   d.module_id AS "ModuleId",
                   m.module_name AS "ModuleName",
                   d.chunk_index AS "ChunkIndex",
                   d.section_title AS "SectionTitle",
                   d.chunk_text AS "ChunkText",
                   d.start_page AS "StartPage",
                   d.end_page AS "EndPage",
                   d.document_name AS "DocumentName",
                   d.image_ids_json AS "ImageIdsJson"
            FROM public.module_doc_chunks d
            JOIN public.project_modules m ON m.module_id = d.module_id
            WHERE d.chunk_id = ANY(@Ids);
            """;

        using var c = await db.OpenAsync();
        return (await c.QueryAsync<ProjectChunk>(sql, new { Ids = ids })).ToList();
    }

    public async Task<List<ProjectChunk>> GetSectionFamilyChunksAsync(int moduleId, string? documentName, string sectionFamily)
    {
        var docName = string.IsNullOrWhiteSpace(documentName) ? null : documentName;
        var family = string.IsNullOrEmpty(sectionFamily) ? null : sectionFamily;
        var prefix = family is null ? null : EscapeLike(family) + " › %";

        const string sqlEmpty = """
            SELECT d.chunk_id AS "ChunkId", d.module_id AS "ModuleId", m.module_name AS "ModuleName",
                   d.chunk_index AS "ChunkIndex", d.section_title AS "SectionTitle", d.chunk_text AS "ChunkText",
                   d.start_page AS "StartPage", d.end_page AS "EndPage", d.document_name AS "DocumentName", d.image_ids_json AS "ImageIdsJson"
            FROM public.module_doc_chunks d
            JOIN public.project_modules m ON m.module_id = d.module_id
            WHERE d.module_id = @ModuleId
              AND ((@DocumentName::text IS NULL AND d.document_name IS NULL) OR d.document_name = @DocumentName)
              AND (d.section_title IS NULL OR d.section_title = '')
            ORDER BY d.chunk_index;
            """;

        const string sqlFamily = """
            SELECT d.chunk_id AS "ChunkId", d.module_id AS "ModuleId", m.module_name AS "ModuleName",
                   d.chunk_index AS "ChunkIndex", d.section_title AS "SectionTitle", d.chunk_text AS "ChunkText",
                   d.start_page AS "StartPage", d.end_page AS "EndPage", d.document_name AS "DocumentName", d.image_ids_json AS "ImageIdsJson"
            FROM public.module_doc_chunks d
            JOIN public.project_modules m ON m.module_id = d.module_id
            WHERE d.module_id = @ModuleId
              AND ((@DocumentName::text IS NULL AND d.document_name IS NULL) OR d.document_name = @DocumentName)
              AND (d.section_title = @SectionFamily OR d.section_title LIKE @FamilyPrefix ESCAPE '\')
            ORDER BY d.chunk_index;
            """;

        using var c = await db.OpenAsync();
        return (await c.QueryAsync<ProjectChunk>(
            family is null ? sqlEmpty : sqlFamily,
            new { ModuleId = moduleId, DocumentName = docName, SectionFamily = family, FamilyPrefix = prefix })).ToList();
    }

    public async Task<List<ProjectSearchMetaRow>> GetProjectMetadataForSearchAsync(int projectId)
    {
        const string sql = """
            SELECT d.module_id AS "ModuleId",
                   m.module_name AS "ModuleName",
                   d.document_name AS "DocumentName",
                   d.section_title AS "SectionTitle",
                   d.chunk_text AS "ChunkText"
            FROM public.module_doc_chunks d
            JOIN public.project_modules m ON m.module_id = d.module_id
            WHERE m.project_id = @ProjectId
            ORDER BY d.module_id, d.document_name, d.chunk_index;
            """;

        using var c = await db.OpenAsync();
        return (await c.QueryAsync<ProjectSearchMetaRow>(sql, new { ProjectId = projectId })).ToList();
    }

    public async Task<List<ModuleVocabRow>> GetModuleVocabularyRowsAsync(int moduleId)
    {
        const string sql = """
            SELECT section_title AS "SectionTitle",
                   chunk_text AS "ChunkText"
            FROM public.module_doc_chunks
            WHERE module_id = @ModuleId
            ORDER BY document_name, chunk_index;
            """;

        using var c = await db.OpenAsync();
        return (await c.QueryAsync<ModuleVocabRow>(sql, new { ModuleId = moduleId })).ToList();
    }

    public Task<List<BackfillChunkRow>> GetAllChunksForBackfillAsync(int batchSize, int afterChunkId) =>
        GetAllChunksForBackfillAsync(batchSize, afterChunkId, projectId: null);

    public async Task<List<BackfillChunkRow>> GetAllChunksForBackfillAsync(int batchSize, int afterChunkId, int? projectId)
    {
        const string sql = """
            SELECT d.chunk_id AS "ChunkId",
                   d.module_id AS "ModuleId",
                   m.project_id AS "ProjectId",
                   m.module_name AS "ModuleName",
                   d.chunk_index AS "ChunkIndex",
                   d.section_title AS "SectionTitle",
                   d.chunk_text AS "ChunkText",
                   d.start_page AS "StartPage",
                   d.end_page AS "EndPage",
                   d.document_name AS "DocumentName",
                   d.image_ids_json AS "ImageIdsJson"
            FROM public.module_doc_chunks d
            JOIN public.project_modules m ON m.module_id = d.module_id
            WHERE d.chunk_id > @AfterChunkId
              AND (@ProjectId::int IS NULL OR m.project_id = @ProjectId)
            ORDER BY d.chunk_id
            LIMIT @BatchSize;
            """;

        using var c = await db.OpenAsync();
        return (await c.QueryAsync<BackfillChunkRow>(sql, new
        {
            BatchSize = Math.Max(1, batchSize),
            AfterChunkId = afterChunkId,
            ProjectId = projectId
        })).ToList();
    }

    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    private static string? CutNullable(string? s, int max) =>
        s is null ? null : (s.Length <= max ? s : s[..max]);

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
