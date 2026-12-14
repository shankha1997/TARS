using System.Data;
using System.Security.Cryptography;
using Dapper;
using Tars.Application.Common;
using Tars.Application.Interfaces.Repositories;
using Tars.Domain.Entities;

namespace Tars.Infrastructure.Persistence;

public sealed class DocumentFileRepository(IDbConnectionFactory db) : IDocumentFileRepository
{
    public async Task SaveAsync(int moduleId, string fileName, string contentType, byte[] content)
    {
        var sha = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        using var c = db.Create();
        await c.ExecuteAsync(
            "dbo.usp_DocumentFiles_Save",
            new
            {
                ModuleId = moduleId,
                FileName = fileName,
                ContentType = contentType,
                SizeBytes = (long)content.Length,
                Sha256 = sha,
                Content = content
            },
            commandType: CommandType.StoredProcedure);
    }

    public async Task<StoredDocumentFile?> GetAsync(int moduleId, string fileName)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<StoredDocumentFile>(
            "dbo.usp_DocumentFiles_Get",
            new { ModuleId = moduleId, FileName = fileName },
            commandType: CommandType.StoredProcedure);
    }

    public async Task<Dictionary<(int ModuleId, string FileName), long>> ListAsync(int projectId)
    {
        using var c = db.Create();
        var rows = await c.QueryAsync<(int ModuleId, string FileName, long SizeBytes)>(
            "dbo.usp_DocumentFiles_ListByProject",
            new { ProjectId = projectId },
            commandType: CommandType.StoredProcedure);
        return rows.ToDictionary(r => (r.ModuleId, r.FileName.ToLowerInvariant()), r => r.SizeBytes);
    }

    public async Task<List<(int ModuleId, string FileName)>> ListProjectFilesAsync(int projectId)
    {
        using var c = db.Create();
        var rows = await c.QueryAsync<(int ModuleId, string FileName, long SizeBytes)>(
            "dbo.usp_DocumentFiles_ListByProject",
            new { ProjectId = projectId },
            commandType: CommandType.StoredProcedure);
        return rows.Select(r => (r.ModuleId, r.FileName)).ToList();
    }

    public async Task<List<string>> ListModuleFilesAsync(int moduleId)
    {
        using var c = db.Create();
        return (await c.QueryAsync<string>(
            "dbo.usp_DocumentFiles_ListByModule",
            new { ModuleId = moduleId },
            commandType: CommandType.StoredProcedure)).ToList();
    }

    public static string ContentTypeFor(string fileName) => DocumentHelper.ContentTypeFor(fileName);
}
