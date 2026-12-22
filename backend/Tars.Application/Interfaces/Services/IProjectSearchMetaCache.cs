using Tars.Application.DTOs.Documents;
using Tars.Application.Services;

namespace Tars.Application.Interfaces.Services;

public interface IProjectSearchMetaCache
{
    Task<ProjectSearchMeta> GetProjectMetaAsync(int projectId, CancellationToken ct = default);
    Task<ModuleSearchVocab> GetModuleVocabularyAsync(int moduleId, CancellationToken ct = default);
    void InvalidateProject(int projectId);
    void InvalidateModule(int moduleId, int? projectId = null);
    void Clear();
}
