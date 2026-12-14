using Microsoft.AspNetCore.Mvc;
using Tars.Application.DTOs.Projects;
using Tars.Application.DTOs.Vector;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;
using Tars.Domain.Catalog;

namespace Tars.Api.Controllers;

[Route("api/projects")]
public sealed class ProjectsController(
    IProjectRepository projects,
    IProjectKeyService keyService,
    IQdrantVectorService qdrant,
    IQdrantSyncService qdrantSync,
    IProjectSearchMetaCache searchMeta,
    ILogger<ProjectsController> log) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<ProjectDto>>> GetAll() =>
        await projects.GetAllAsync();

    [HttpGet("{projectId:int}")]
    public async Task<ActionResult<ProjectDto>> Get(int projectId)
    {
        var p = await projects.GetDtoAsync(projectId);
        return p is null ? NotFoundError($"Project {projectId} was not found.") : p;
    }

    [HttpPost]
    public async Task<ActionResult<ProjectCreatedDto>> Create(ProjectUpsertDto dto)
    {
        Normalize(dto);
        if (await projects.GetByCodeAsync(dto.ProjectCode) != null)
            return ConflictError($"Project code '{dto.ProjectCode}' already exists.");

        var (plainKey, hash, prefix, enc) = keyService.GenerateKey();
        var id = await projects.CreateAsync(dto, hash, prefix, enc);
        var created = (await projects.GetDtoAsync(id))!;
        return CreatedAtAction(nameof(Get), new { projectId = id }, new ProjectCreatedDto(created, plainKey));
    }

    [HttpPut("{projectId:int}")]
    public async Task<ActionResult<ProjectDto>> Update(int projectId, ProjectUpsertDto dto)
    {
        Normalize(dto);
        if (await projects.GetByCodeAsync(dto.ProjectCode) is { } other && other.ProjectId != projectId)
            return ConflictError($"Project code '{dto.ProjectCode}' is used by another project.");
        if (!await projects.UpdateAsync(projectId, dto))
            return NotFoundError($"Project {projectId} was not found.");
        return (await projects.GetDtoAsync(projectId))!;
    }

    [HttpGet("{projectId:int}/api-key")]
    public async Task<ActionResult<ProjectApiKeyDto>> GetApiKey(int projectId)
    {
        var p = await projects.GetAsync(projectId);
        if (p is null) return NotFoundError($"Project {projectId} was not found.");
        var plain = keyService.TryDecrypt(p.ProjectApiKeyEnc);
        if (string.IsNullOrWhiteSpace(plain))
            return ConflictError("Stored API key cannot be decrypted; rotate the project API key to generate a fresh key.");
        return new ProjectApiKeyDto(p.ProjectId, p.ProjectCode, p.ProjectApiKeyPrefix, plain);
    }

    [HttpPost("{projectId:int}/rotate-api-key")]
    public async Task<ActionResult<ProjectApiKeyDto>> RotateApiKey(int projectId)
    {
        var p = await projects.GetAsync(projectId);
        if (p is null) return NotFoundError($"Project {projectId} was not found.");

        var (plain, hash, prefix, enc) = keyService.GenerateKey();
        await projects.UpdateApiKeyAsync(projectId, hash, prefix, enc);
        return new ProjectApiKeyDto(p.ProjectId, p.ProjectCode, prefix, plain);
    }

    [HttpDelete("{projectId:int}")]
    public async Task<IActionResult> Delete(int projectId, CancellationToken ct)
    {
        if (!await projects.DeleteAsync(projectId))
            return NotFoundError($"Project {projectId} was not found.");
        searchMeta.InvalidateProject(projectId);
        if (await qdrant.IsConfiguredAsync(ct))
        {
            try { await qdrant.DeleteByProjectAsync(projectId, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            { log.LogWarning("Qdrant delete for project {Project} failed ({Msg}).", projectId, ex.Message); }
        }
        return NoContent();
    }

    [HttpPost("{projectId:int}/vector/sync")]
    public async Task<ActionResult<VectorSyncResultDto>> SyncToVectorStore(int projectId, CancellationToken ct)
    {
        if (await projects.GetAsync(projectId) is null)
            return NotFoundError($"Project {projectId} was not found.");
        if (!await qdrant.IsConfiguredAsync(ct))
            return ConflictError("Qdrant Cloud is not configured (ensure Qdrant is enabled and an API key is set).");
        try
        {
            return await qdrantSync.SyncProjectAsync(projectId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            var (status, cat, step, msg) = qdrant.DescribeFailure(ex);
            log.LogWarning("Qdrant sync for project {Project} failed ({Category} at {Step}): {Msg}", projectId, cat, step, msg);
            return Fail(status, msg);
        }
    }

    private static void Normalize(ProjectUpsertDto d)
    {
        d.ProjectCode = d.ProjectCode.Trim().ToLowerInvariant();
        d.ProjectName = d.ProjectName.Trim();
        d.Description = Clean(d.Description);
        d.DefaultModel = Clean(d.DefaultModel);
        d.DefaultAnalysisMode = AnalysisModes.Normalize(d.DefaultAnalysisMode);
        d.StrictnessThreshold = Math.Clamp(d.StrictnessThreshold, 0.25, 0.90);
    }
}
