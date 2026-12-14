using Tars.Application.DTOs.Documents;
using Tars.Domain.Entities;

namespace Tars.Application.Interfaces.Repositories;

public interface IModuleRepository
{
    Task<List<ProjectModule>> GetByProjectAsync(int projectId);
    Task<ProjectModule?> GetAsync(int moduleId);
    Task<int> CreateAsync(int projectId, string moduleName, string? description, string? tags, string? routePattern);
    Task<bool> UpdateAsync(int projectId, int moduleId, string moduleName, string? description, string? tags, string? routePattern);
    Task<bool> DeleteAsync(int projectId, int moduleId);
    Task<int> GetOrCreateDefaultModuleIdAsync(int projectId);
    Task<List<int>> FindProjectDocumentModuleIdsAsync(int projectId, string fileName);
    Task<List<string>> GetMatchingDocumentNamesAsync(int moduleId, string fileName);
    Task<bool> RemoveDocumentAsync(int moduleId, string fileName);
    Task<bool> RemoveProjectDocumentAsync(int projectId, string fileName);
    Task<List<ModuleDocChunk>> ReplaceDocumentAsync(int moduleId, string fileName, IReadOnlyList<ModuleDocChunk> chunks, int pageCount, int ocrPages);
    Task<(List<ModuleDocChunk> Chunks, List<DocImageMeta> Images)> ReplaceDocumentWithImagesAsync(
        int moduleId,
        string fileName,
        int pageCount,
        int ocrPages,
        IReadOnlyList<ExtractedDocImage> images,
        Func<IReadOnlyList<DocImageMeta>, IReadOnlyList<ModuleDocChunk>> chunkBuilder);
    Task<List<ModuleDocumentDto>> GetDocumentsAsync(int projectId);
    Task<List<ModuleDocChunk>> GetChunksAsync(int moduleId);
    Task<List<ModuleDocChunk>> GetChunkSummariesAsync(int moduleId);
    Task<List<ProjectChunk>> GetProjectChunksAsync(int projectId, int? moduleId = null);
    Task<List<ProjectChunk>> GetProjectChunksFilteredAsync(int projectId, string? documentName = null);
    Task<List<ProjectChunk>> GetChunksByIdsAsync(IEnumerable<int> chunkIds);
    Task<List<ProjectChunk>> GetSectionFamilyChunksAsync(int moduleId, string? documentName, string sectionFamily);
    Task<List<ProjectSearchMetaRow>> GetProjectMetadataForSearchAsync(int projectId);
    Task<List<ModuleVocabRow>> GetModuleVocabularyRowsAsync(int moduleId);
    Task<List<BackfillChunkRow>> GetAllChunksForBackfillAsync(int batchSize, int afterChunkId);
    Task<List<BackfillChunkRow>> GetAllChunksForBackfillAsync(int batchSize, int afterChunkId, int? projectId);
}
