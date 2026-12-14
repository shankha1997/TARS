using Tars.Application.DTOs.Documents;

namespace Tars.Application.Interfaces.Repositories;

public interface IBrdUploadRepository
{
    Task AddIndexedAsync(BrdUploadResultDto result, long fileSizeBytes);
    Task AddFailedAsync(int moduleId, string fileName, long fileSizeBytes, string error);
    Task<List<BrdUploadLogDto>> ListAsync(int projectId, int? moduleId);
}
