using Tars.Domain.Entities;

namespace Tars.Application.Interfaces.Repositories;

public interface IDocumentFileRepository
{
    Task SaveAsync(int moduleId, string fileName, string contentType, byte[] content);
    Task<StoredDocumentFile?> GetAsync(int moduleId, string fileName);
    Task<Dictionary<(int ModuleId, string FileName), long>> ListAsync(int projectId);
    Task<List<(int ModuleId, string FileName)>> ListProjectFilesAsync(int projectId);
    Task<List<string>> ListModuleFilesAsync(int moduleId);
}
