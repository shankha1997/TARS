using Tars.Application.DTOs.Documents;

namespace Tars.Application.Interfaces.Services;

public interface IRagDocumentService
{
    Task<BrdUploadResultDto> IndexAsync(int moduleId, string fileName, byte[] data, CancellationToken ct = default);
    Task<List<string>> RetrieveAsync(int moduleId, string query, int topK = 5, CancellationToken ct = default);
}
