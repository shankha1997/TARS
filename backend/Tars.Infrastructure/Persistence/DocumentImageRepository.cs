using Dapper;
using Npgsql;
using Tars.Application.Common;
using Tars.Application.Interfaces.Repositories;
using Tars.Domain.Entities;
using Tars.Infrastructure.External.Supabase;

namespace Tars.Infrastructure.Persistence;

public sealed class DocumentImageRepository(IDbConnectionFactory db, ISupabaseStorageService storage) : IDocumentImageRepository
{
    public async Task<List<DocImageMeta>> ReplaceAsync(int moduleId, string documentName, IReadOnlyList<ExtractedDocImage> images)
    {
        using var conn = await db.OpenAsync();
        var projectId = await conn.ExecuteScalarAsync<int?>(
            "SELECT project_id FROM public.project_modules WHERE module_id = @ModuleId;",
            new { ModuleId = moduleId });

        if (projectId is not int pid)
            throw new InvalidOperationException($"Module {moduleId} was not found.");

        await using var tx = await conn.BeginTransactionAsync();
        var (saved, stale, uploaded) = await ReplaceOnTransactionAsync(conn, tx, storage, pid, moduleId, documentName, images);
        try
        {
            await tx.CommitAsync();
        }
        catch
        {
            await storage.DeleteObjectsAsync(uploaded);
            throw;
        }

        if (stale.Count > 0)
            await storage.DeleteObjectsAsync(stale);

        return saved;
    }

    internal static async Task<(List<DocImageMeta> Saved, List<(string Bucket, string Path)> Stale, List<(string Bucket, string Path)> Uploaded)> ReplaceOnTransactionAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        ISupabaseStorageService storage,
        int projectId,
        int moduleId,
        string documentName,
        IReadOnlyList<ExtractedDocImage> images)
    {
        var docName = Cut(documentName, 255);
        var existing = (await conn.QueryAsync<(string Bucket, string Path)>(
            "SELECT storage_bucket AS \"Bucket\", storage_path AS \"Path\" FROM public.module_doc_images WHERE module_id = @ModuleId AND document_name = @DocName;",
            new { ModuleId = moduleId, DocName = docName },
            tx)).ToList();

        var bucket = storage.ImagesBucket;
        var uploaded = new List<(string Bucket, string Path)>(images.Count);
        var newPaths = new HashSet<string>(StringComparer.Ordinal);

        try
        {
            var objectPaths = new string[images.Count];
            for (var i = 0; i < images.Count; i++)
            {
                var img = images[i];
                var path = SupabaseStorageService.BuildImageObjectPath(
                    projectId, moduleId, docName, img.PageNumber, img.FigureOrder, img.Sha256, img.ContentType);
                await storage.UploadAsync(bucket, path, img.Content, img.ContentType);
                objectPaths[i] = path;
                uploaded.Add((bucket, path));
                newPaths.Add(path);
            }

            await conn.ExecuteAsync(
                "DELETE FROM public.module_doc_images WHERE module_id = @ModuleId AND document_name = @DocName;",
                new { ModuleId = moduleId, DocName = docName },
                tx);

            if (images.Count == 0)
            {
                var staleEmpty = existing.Where(x => !newPaths.Contains(x.Path)).ToList();
                return ([], staleEmpty, uploaded);
            }

            const string insertSql = """
                WITH inserted AS (
                    INSERT INTO public.module_doc_images
                        (module_id, document_name, page_number, figure_order, section_title, section_family,
                         caption, content_type, width, height, sha256, storage_bucket, storage_path, size_bytes)
                    SELECT @ModuleId, @DocName, u.page_number, u.figure_order, u.section_title, u.section_family,
                           u.caption, u.content_type, u.width, u.height, u.sha256, u.storage_bucket, u.storage_path, u.size_bytes
                    FROM UNNEST(
                        @SortOrders, @PageNumbers, @FigureOrders, @SectionTitles, @SectionFamilies,
                        @Captions, @ContentTypes, @Widths, @Heights, @Sha256s, @Buckets, @Paths, @Sizes
                    ) WITH ORDINALITY AS u(
                        sort_order, page_number, figure_order, section_title, section_family,
                        caption, content_type, width, height, sha256, storage_bucket, storage_path, size_bytes, ord
                    )
                    ORDER BY u.sort_order
                    RETURNING image_id, module_id, document_name, page_number, figure_order,
                              section_title, section_family, caption, content_type, width, height, sha256
                )
                SELECT image_id AS "ImageId",
                       module_id AS "ModuleId",
                       document_name AS "DocumentName",
                       page_number AS "PageNumber",
                       figure_order AS "FigureOrder",
                       section_title AS "SectionTitle",
                       section_family AS "SectionFamily",
                       caption AS "Caption",
                       content_type AS "ContentType",
                       width AS "Width",
                       height AS "Height",
                       sha256 AS "Sha256"
                FROM inserted
                ORDER BY page_number, figure_order, image_id;
                """;

            var saved = (await conn.QueryAsync<DocImageMeta>(insertSql, new
            {
                ModuleId = moduleId,
                DocName = docName,
                SortOrders = Enumerable.Range(0, images.Count).ToArray(),
                PageNumbers = images.Select(i => i.PageNumber).ToArray(),
                FigureOrders = images.Select(i => i.FigureOrder).ToArray(),
                SectionTitles = images.Select(i => CutNullable(i.SectionTitle, 255)).ToArray(),
                SectionFamilies = images.Select(i => CutNullable(i.SectionFamily, 255)).ToArray(),
                Captions = images.Select(i => CutNullable(i.Caption, 500)).ToArray(),
                ContentTypes = images.Select(i => Cut(i.ContentType, 50)).ToArray(),
                Widths = images.Select(i => i.Width).ToArray(),
                Heights = images.Select(i => i.Height).ToArray(),
                Sha256s = images.Select(i => Cut(i.Sha256, 64)).ToArray(),
                Buckets = Enumerable.Repeat(bucket, images.Count).ToArray(),
                Paths = objectPaths,
                Sizes = images.Select(i => (long)i.Content.Length).ToArray()
            }, tx)).ToList();

            var stale = existing.Where(x => !string.Equals(x.Bucket, bucket, StringComparison.Ordinal) || !newPaths.Contains(x.Path)).ToList();
            return (saved, stale, uploaded);
        }
        catch
        {
            await storage.DeleteObjectsAsync(uploaded);
            throw;
        }
    }

    public async Task DeleteByDocumentAsync(int moduleId, string documentName)
    {
        using var conn = await db.OpenAsync();
        var objects = (await conn.QueryAsync<(string Bucket, string Path)>(
            "DELETE FROM public.module_doc_images WHERE module_id = @ModuleId AND document_name = @DocName RETURNING storage_bucket AS \"Bucket\", storage_path AS \"Path\";",
            new { ModuleId = moduleId, DocName = Cut(documentName, 255) })).ToList();

        if (objects.Count > 0)
            await storage.DeleteObjectsAsync(objects);
    }

    public async Task<List<DocImageMeta>> GetMetadataByIdsAsync(IEnumerable<int> imageIds)
    {
        var ids = imageIds.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0) return [];

        const string sql = """
            SELECT image_id AS "ImageId",
                   module_id AS "ModuleId",
                   document_name AS "DocumentName",
                   page_number AS "PageNumber",
                   figure_order AS "FigureOrder",
                   section_title AS "SectionTitle",
                   section_family AS "SectionFamily",
                   caption AS "Caption",
                   content_type AS "ContentType",
                   width AS "Width",
                   height AS "Height",
                   sha256 AS "Sha256"
            FROM public.module_doc_images
            WHERE image_id = ANY(@Ids);
            """;

        using var conn = await db.OpenAsync();
        return (await conn.QueryAsync<DocImageMeta>(sql, new { Ids = ids })).ToList();
    }

    public async Task<List<DocImageMeta>> GetMetadataBySectionFamilyAsync(int moduleId, string documentName, string sectionFamily)
    {
        var docName = Cut(documentName, 255);
        var family = string.IsNullOrWhiteSpace(sectionFamily) ? null : Cut(sectionFamily, 255);

        const string sqlNull = """
            SELECT image_id AS "ImageId", module_id AS "ModuleId", document_name AS "DocumentName",
                   page_number AS "PageNumber", figure_order AS "FigureOrder", section_title AS "SectionTitle",
                   section_family AS "SectionFamily", caption AS "Caption", content_type AS "ContentType",
                   width AS "Width", height AS "Height", sha256 AS "Sha256"
            FROM public.module_doc_images
            WHERE module_id = @ModuleId
              AND document_name = @DocName
              AND (section_family IS NULL OR section_family = '')
            ORDER BY page_number, figure_order;
            """;

        const string sqlFamily = """
            SELECT image_id AS "ImageId", module_id AS "ModuleId", document_name AS "DocumentName",
                   page_number AS "PageNumber", figure_order AS "FigureOrder", section_title AS "SectionTitle",
                   section_family AS "SectionFamily", caption AS "Caption", content_type AS "ContentType",
                   width AS "Width", height AS "Height", sha256 AS "Sha256"
            FROM public.module_doc_images
            WHERE module_id = @ModuleId
              AND document_name = @DocName
              AND section_family = @SectionFamily
            ORDER BY page_number, figure_order;
            """;

        using var conn = await db.OpenAsync();
        return (await conn.QueryAsync<DocImageMeta>(
            family is null ? sqlNull : sqlFamily,
            new { ModuleId = moduleId, DocName = docName, SectionFamily = family })).ToList();
    }

    public async Task<List<DocImageMeta>> GetByModuleAsync(int moduleId)
    {
        const string sql = """
            SELECT image_id AS "ImageId", module_id AS "ModuleId", document_name AS "DocumentName",
                   page_number AS "PageNumber", figure_order AS "FigureOrder", section_title AS "SectionTitle",
                   section_family AS "SectionFamily", caption AS "Caption", content_type AS "ContentType",
                   width AS "Width", height AS "Height", sha256 AS "Sha256"
            FROM public.module_doc_images
            WHERE module_id = @ModuleId
            ORDER BY document_name, page_number, figure_order;
            """;

        using var conn = await db.OpenAsync();
        return (await conn.QueryAsync<DocImageMeta>(sql, new { ModuleId = moduleId })).ToList();
    }

    public async Task<List<DocImageMeta>> GetByProjectAsync(int projectId, string? documentName = null)
    {
        var docName = string.IsNullOrWhiteSpace(documentName) ? null : Cut(documentName.Trim(), 255);
        const string sql = """
            SELECT i.image_id AS "ImageId", i.module_id AS "ModuleId", i.document_name AS "DocumentName",
                   i.page_number AS "PageNumber", i.figure_order AS "FigureOrder", i.section_title AS "SectionTitle",
                   i.section_family AS "SectionFamily", i.caption AS "Caption", i.content_type AS "ContentType",
                   i.width AS "Width", i.height AS "Height", i.sha256 AS "Sha256"
            FROM public.module_doc_images i
            JOIN public.project_modules m ON m.module_id = i.module_id
            WHERE m.project_id = @ProjectId
              AND (@DocumentName::text IS NULL OR i.document_name = @DocumentName)
            ORDER BY i.document_name, i.page_number, i.figure_order;
            """;

        using var conn = await db.OpenAsync();
        return (await conn.QueryAsync<DocImageMeta>(sql, new { ProjectId = projectId, DocumentName = docName })).ToList();
    }

    public async Task<DocImageBinary?> GetBinaryAsync(int imageId)
    {
        const string sql = """
            SELECT image_id AS "ImageId",
                   module_id AS "ModuleId",
                   document_name AS "DocumentName",
                   content_type AS "ContentType",
                   storage_bucket AS "StorageBucket",
                   storage_path AS "StoragePath"
            FROM public.module_doc_images
            WHERE image_id = @ImageId;
            """;

        using var conn = await db.OpenAsync();
        var meta = await conn.QuerySingleOrDefaultAsync<ImageMetaRow>(sql, new { ImageId = imageId });
        if (meta is null) return null;

        var bytes = await storage.DownloadAsync(meta.StorageBucket, meta.StoragePath);
        if (bytes is null) return null;

        return new DocImageBinary
        {
            ImageId = meta.ImageId,
            ModuleId = meta.ModuleId,
            DocumentName = meta.DocumentName,
            ContentType = meta.ContentType,
            Content = bytes
        };
    }

    public static List<int> ParseIds(string? imageIdsJson) => DocumentHelper.ParseImageIds(imageIdsJson);

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
    private static string? CutNullable(string? s, int max) => s is null ? null : Cut(s, max);

    private sealed class ImageMetaRow
    {
        public int ImageId { get; set; }
        public int ModuleId { get; set; }
        public string DocumentName { get; set; } = "";
        public string ContentType { get; set; } = "";
        public string StorageBucket { get; set; } = "";
        public string StoragePath { get; set; } = "";
    }
}
