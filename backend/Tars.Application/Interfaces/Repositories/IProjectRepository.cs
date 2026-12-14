using Tars.Application.DTOs.Projects;
using Tars.Domain.Entities;

namespace Tars.Application.Interfaces.Repositories;

public interface IProjectRepository
{
    Task<List<ProjectDto>> GetAllAsync();
    Task<ProjectDto?> GetDtoAsync(int projectId);
    Task<Project?> GetAsync(int projectId);
    Task<Project?> GetByCodeAsync(string code);
    Task<int> CreateAsync(ProjectUpsertDto dto, string apiKeyHash, string apiKeyPrefix, string apiKeyEnc);
    Task<bool> UpdateAsync(int projectId, ProjectUpsertDto dto);
    Task<bool> UpdateApiKeyAsync(int projectId, string apiKeyHash, string apiKeyPrefix, string apiKeyEnc);
    Task<bool> DeleteAsync(int projectId);
}
