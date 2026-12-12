using System.Data;
using System.Text.Json;
using Dapper;

namespace Tars.Api.Data;

public sealed record ExtractedDocImage(
    int PageNumber,
    int FigureOrder,
    string? SectionTitle,
    string? SectionFamily,
    string? Caption,
    string ContentType,
    int Width,
    int Height,
    string Sha256,
    byte[] Content);

public sealed class DocImageMeta
{
    public int ImageId { get; set; }
    public int ModuleId { get; set; }
    public string DocumentName { get; set; } = "";
    public int PageNumber { get; set; }
    public int FigureOrder { get; set; }
    public string? SectionTitle { get; set; }
    public string? SectionFamily { get; set; }
    public string? Caption { get; set; }
    public string ContentType { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public string Sha256 { get; set; } = "";
}

public sealed class DocImageBinary
{
    public int ImageId { get; set; }
    public int ModuleId { get; set; }
    public string DocumentName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public byte[] Content { get; set; } = [];
}

/// <summary>Stores and queries extracted diagrams/screenshots (dbo.ModuleDocImages).</summary>
public sealed class DocumentImageRepository(IDbConnectionFactory db)
{
    private const string MetaColumns =
        "ImageId, ModuleId, DocumentName, PageNumber, FigureOrder, SectionTitle, SectionFamily, Caption, ContentType, Width, Height, Sha256";

    /// Replaces all stored images for (moduleId, documentName) inside an optional transaction, returning persisted metadata with generated ImageIds.
    public async Task<List<DocImageMeta>> ReplaceAsync(
        int moduleId,
        string documentName,
        IReadOnlyList<ExtractedDocImage> images,
        IDbTransaction? tx = null)
    {
        if (tx is not null)
            return await ReplaceOnConnectionAsync(tx.Connection!, tx, moduleId, documentName, images);

        using var conn = await db.OpenAsync();
        using var ownTx = conn.BeginTransaction();
        var result = await ReplaceOnConnectionAsync(conn, ownTx, moduleId, documentName, images);
        ownTx.Commit();
        return result;
    }

    private static async Task<List<DocImageMeta>> ReplaceOnConnectionAsync(
        IDbConnection conn,
        IDbTransaction tx,
        int moduleId,
        string documentName,
        IReadOnlyList<ExtractedDocImage> images)
    {
        var docName = Cut(documentName, 255);
        await conn.ExecuteAsync(
            "DELETE FROM dbo.ModuleDocImages WHERE ModuleId = @moduleId AND DocumentName = @docName",
            new { moduleId, docName }, tx);

        var inserted = new List<DocImageMeta>(images.Count);
        foreach (var img in images)
        {
            var sectionTitle = img.SectionTitle is null ? null : Cut(img.SectionTitle, 255);
            var sectionFamily = img.SectionFamily is null ? null : Cut(img.SectionFamily, 255);
            var caption = img.Caption is null ? null : Cut(img.Caption, 500);
            var contentType = Cut(img.ContentType, 50);
            var sha256 = Cut(img.Sha256, 64);

            var id = await conn.ExecuteScalarAsync<int>(
                """
                INSERT INTO dbo.ModuleDocImages
                    (ModuleId, DocumentName, PageNumber, FigureOrder, SectionTitle, SectionFamily, Caption, ContentType, Width, Height, Sha256, Content)
                OUTPUT INSERTED.ImageId
                VALUES
                    (@moduleId, @docName, @PageNumber, @FigureOrder, @sectionTitle, @sectionFamily, @caption, @contentType, @Width, @Height, @sha256, @Content)
                """,
                new
                {
                    moduleId,
                    docName,
                    img.PageNumber,
                    img.FigureOrder,
                    sectionTitle,
                    sectionFamily,
                    caption,
                    contentType,
                    img.Width,
                    img.Height,
                    sha256,
                    img.Content
                },
                tx);

            inserted.Add(new DocImageMeta
            {
                ImageId = id,
                ModuleId = moduleId,
                DocumentName = docName,
                PageNumber = img.PageNumber,
                FigureOrder = img.FigureOrder,
                SectionTitle = sectionTitle,
                SectionFamily = sectionFamily,
                Caption = caption,
                ContentType = contentType,
                Width = img.Width,
                Height = img.Height,
                Sha256 = sha256
            });
        }
        return inserted;
    }

    public async Task DeleteByDocumentAsync(int moduleId, string documentName, IDbTransaction? tx = null)
    {
        var docName = Cut(documentName, 255);
        if (tx is not null)
        {
            await tx.Connection!.ExecuteAsync(
                "DELETE FROM dbo.ModuleDocImages WHERE ModuleId = @moduleId AND DocumentName = @docName",
                new { moduleId, docName }, tx);
            return;
        }
        using var conn = db.Create();
        await conn.ExecuteAsync(
            "DELETE FROM dbo.ModuleDocImages WHERE ModuleId = @moduleId AND DocumentName = @docName",
            new { moduleId, docName });
    }

    public async Task<List<DocImageMeta>> GetMetadataByIdsAsync(IEnumerable<int> imageIds)
    {
        var ids = imageIds.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0) return [];
        using var conn = db.Create();
        var result = new List<DocImageMeta>(ids.Length);
        foreach (var batch in ids.Chunk(500))
        {
            var rows = await conn.QueryAsync<DocImageMeta>(
                $"SELECT {MetaColumns} FROM dbo.ModuleDocImages WHERE ImageId IN @ids",
                new { ids = batch });
            result.AddRange(rows);
        }
        return result;
    }

    public async Task<List<DocImageMeta>> GetMetadataBySectionFamilyAsync(int moduleId, string documentName, string sectionFamily)
    {
        using var conn = db.Create();
        var docName = Cut(documentName, 255);
        if (string.IsNullOrWhiteSpace(sectionFamily))
        {
            return (await conn.QueryAsync<DocImageMeta>(
                $"SELECT {MetaColumns} FROM dbo.ModuleDocImages " +
                "WHERE ModuleId = @moduleId AND DocumentName = @docName AND (SectionFamily IS NULL OR SectionFamily = N'') " +
                "ORDER BY PageNumber, FigureOrder",
                new { moduleId, docName })).ToList();
        }
        return (await conn.QueryAsync<DocImageMeta>(
            $"SELECT {MetaColumns} FROM dbo.ModuleDocImages " +
            "WHERE ModuleId = @moduleId AND DocumentName = @docName AND SectionFamily = @family " +
            "ORDER BY PageNumber, FigureOrder",
            new { moduleId, docName, family = Cut(sectionFamily, 255) })).ToList();
    }

    public async Task<List<DocImageMeta>> GetByModuleAsync(int moduleId)
    {
        using var conn = db.Create();
        return (await conn.QueryAsync<DocImageMeta>(
            $"SELECT {MetaColumns} FROM dbo.ModuleDocImages WHERE ModuleId = @moduleId ORDER BY DocumentName, PageNumber, FigureOrder",
            new { moduleId })).ToList();
    }

    public async Task<List<DocImageMeta>> GetByProjectAsync(int projectId, string? documentName = null)
    {
        using var conn = db.Create();
        var docName = string.IsNullOrWhiteSpace(documentName) ? null : Cut(documentName.Trim(), 255);
        return (await conn.QueryAsync<DocImageMeta>($"""
            SELECT i.ImageId, i.ModuleId, i.DocumentName, i.PageNumber, i.FigureOrder,
                   i.SectionTitle, i.SectionFamily, i.Caption, i.ContentType, i.Width, i.Height, i.Sha256
            FROM dbo.ModuleDocImages i
            JOIN dbo.ProjectModules m ON m.ModuleId = i.ModuleId
            WHERE m.ProjectId = @projectId AND (@docName IS NULL OR i.DocumentName = @docName)
            ORDER BY i.DocumentName, i.PageNumber, i.FigureOrder
            """, new { projectId, docName })).ToList();
    }

    public async Task<DocImageBinary?> GetBinaryAsync(int imageId)
    {
        using var conn = db.Create();
        return await conn.QuerySingleOrDefaultAsync<DocImageBinary>(
            "SELECT ImageId, ModuleId, DocumentName, ContentType, Content FROM dbo.ModuleDocImages WHERE ImageId = @imageId",
            new { imageId });
    }

    public static List<int> ParseIds(string? imageIdsJson)
    {
        if (string.IsNullOrWhiteSpace(imageIdsJson)) return [];
        try
        {
            var list = JsonSerializer.Deserialize<List<int>>(imageIdsJson);
            return list?.Where(id => id > 0).Distinct().ToList() ?? [];
        }
        catch { return []; }
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
}

