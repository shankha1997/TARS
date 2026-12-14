using Tars.Domain.Entities;

namespace Tars.Application.Interfaces.Repositories;

public interface IDocumentImageRepository
{
    Task<List<DocImageMeta>> ReplaceAsync(int moduleId, string documentName, IReadOnlyList<ExtractedDocImage> images);
    Task DeleteByDocumentAsync(int moduleId, string documentName);
    Task<List<DocImageMeta>> GetMetadataByIdsAsync(IEnumerable<int> imageIds);
    Task<List<DocImageMeta>> GetMetadataBySectionFamilyAsync(int moduleId, string documentName, string sectionFamily);
    Task<List<DocImageMeta>> GetByModuleAsync(int moduleId);
    Task<List<DocImageMeta>> GetByProjectAsync(int projectId, string? documentName = null);
    Task<DocImageBinary?> GetBinaryAsync(int imageId);
}
