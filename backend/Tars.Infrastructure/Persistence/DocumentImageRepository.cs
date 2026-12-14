using System.Data;
using Dapper;
using Tars.Application.Common;
using Tars.Application.Interfaces.Repositories;
using Tars.Domain.Entities;

namespace Tars.Infrastructure.Persistence;

public sealed class DocumentImageRepository(IDbConnectionFactory db) : IDocumentImageRepository
{
    public async Task<List<DocImageMeta>> ReplaceAsync(int moduleId, string documentName, IReadOnlyList<ExtractedDocImage> images)
    {
        using var conn = await db.OpenAsync();
        using var tx = conn.BeginTransaction();
        var result = await ReplaceOnTransactionAsync(conn, tx, moduleId, documentName, images);
        tx.Commit();
        return result;
    }

    internal static async Task<List<DocImageMeta>> ReplaceOnTransactionAsync(
        IDbConnection conn,
        IDbTransaction tx,
        int moduleId,
        string documentName,
        IReadOnlyList<ExtractedDocImage> images)
    {
        var docName = Cut(documentName, 255);
        return (await conn.QueryAsync<DocImageMeta>(
            "dbo.usp_DocumentImages_Replace",
            new
            {
                ModuleId = moduleId,
                DocumentName = docName,
                Images = TvpParameters.DocImageInsertList(images)
            },
            tx,
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public async Task DeleteByDocumentAsync(int moduleId, string documentName)
    {
        using var conn = db.Create();
        await conn.ExecuteAsync(
            "dbo.usp_DocumentImages_DeleteByDocument",
            new { ModuleId = moduleId, DocumentName = Cut(documentName, 255) },
            commandType: CommandType.StoredProcedure);
    }

    public async Task<List<DocImageMeta>> GetMetadataByIdsAsync(IEnumerable<int> imageIds)
    {
        var ids = imageIds.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0) return [];
        using var conn = db.Create();
        return (await conn.QueryAsync<DocImageMeta>(
            "dbo.usp_DocumentImages_GetMetaByIds",
            new { Ids = TvpParameters.IntIdList(ids) },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public async Task<List<DocImageMeta>> GetMetadataBySectionFamilyAsync(int moduleId, string documentName, string sectionFamily)
    {
        using var conn = db.Create();
        var docName = Cut(documentName, 255);
        var family = string.IsNullOrWhiteSpace(sectionFamily) ? null : Cut(sectionFamily, 255);
        return (await conn.QueryAsync<DocImageMeta>(
            "dbo.usp_DocumentImages_GetMetaBySectionFamily",
            new { ModuleId = moduleId, DocumentName = docName, SectionFamily = family },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public async Task<List<DocImageMeta>> GetByModuleAsync(int moduleId)
    {
        using var conn = db.Create();
        return (await conn.QueryAsync<DocImageMeta>(
            "dbo.usp_DocumentImages_GetByModule",
            new { ModuleId = moduleId },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public async Task<List<DocImageMeta>> GetByProjectAsync(int projectId, string? documentName = null)
    {
        using var conn = db.Create();
        var docName = string.IsNullOrWhiteSpace(documentName) ? null : Cut(documentName.Trim(), 255);
        return (await conn.QueryAsync<DocImageMeta>(
            "dbo.usp_DocumentImages_GetByProject",
            new { ProjectId = projectId, DocumentName = docName },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public async Task<DocImageBinary?> GetBinaryAsync(int imageId)
    {
        using var conn = db.Create();
        return await conn.QuerySingleOrDefaultAsync<DocImageBinary>(
            "dbo.usp_DocumentImages_GetBinary",
            new { ImageId = imageId },
            commandType: CommandType.StoredProcedure);
    }

    public static List<int> ParseIds(string? imageIdsJson) => DocumentHelper.ParseImageIds(imageIdsJson);

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
}
