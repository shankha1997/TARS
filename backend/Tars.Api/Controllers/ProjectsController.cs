using Microsoft.AspNetCore.Mvc;
using Tars.Api.Data;
using Tars.Api.Models;
using Tars.Api.Services;

namespace Tars.Api.Controllers;

/// TestPassword is write-only: GET responses expose only HasPassword.
[Route("api/projects")]
public sealed class ProjectsController(
    ProjectRepository projects,
    TeamRepository teams,
    QdrantVectorService qdrant,
    QdrantSyncService qdrantSync,
    ProjectSearchMetaCache searchMeta,
    IWebHostEnvironment env,
    ILogger<ProjectsController> log) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<ProjectDto>>> GetAll()
    {
        var list = await projects.GetAllAsync();
        list.ForEach(Decorate);
        return list;
    }

    [HttpGet("{projectId:int}")]
    public async Task<ActionResult<ProjectDto>> Get(int projectId)
    {
        var p = await projects.GetDtoAsync(projectId);
        if (p is null) return NotFoundError($"Project {projectId} was not found.");
        Decorate(p);
        return p;
    }

    [HttpPost]
    public async Task<ActionResult<ProjectDto>> Create(ProjectUpsertDto dto)
    {
        if (Normalize(dto) is { } error) return BadRequestError(error);
        if (await projects.GetByCodeAsync(dto.ProjectCode) != null) return ConflictError($"Project code '{dto.ProjectCode}' already exists.");
        if (dto.TeamId is int tid && await teams.GetAsync(tid) is null) return BadRequestError($"Team {tid} does not exist.");
        var id = await projects.CreateAsync(dto);
        var created = (await projects.GetDtoAsync(id))!;
        Decorate(created);
        return CreatedAtAction(nameof(Get), new { projectId = id }, created);
    }

    [HttpPut("{projectId:int}")]
    public async Task<ActionResult<ProjectDto>> Update(int projectId, ProjectUpsertDto dto)
    {
        if (Normalize(dto) is { } error) return BadRequestError(error);
        if (await projects.GetByCodeAsync(dto.ProjectCode) is { } other && other.ProjectId != projectId)
            return ConflictError($"Project code '{dto.ProjectCode}' is used by another project.");
        if (dto.TeamId is int tid && await teams.GetAsync(tid) is null) return BadRequestError($"Team {tid} does not exist.");
        if (!await projects.UpdateAsync(projectId, dto)) return NotFoundError($"Project {projectId} was not found.");
        var updated = (await projects.GetDtoAsync(projectId))!;
        Decorate(updated);
        return updated;
    }

    [HttpDelete("{projectId:int}")]
    public async Task<IActionResult> Delete(int projectId, CancellationToken ct)
    {
        if (!await projects.DeleteAsync(projectId))
            return NotFoundError($"Project {projectId} was not found.");
        searchMeta.InvalidateProject(projectId);
        if (qdrant.IsEnabled)
        {
            try { await qdrant.DeleteByProjectAsync(projectId, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            { log.LogWarning("Qdrant delete for project {Project} failed ({Msg}).", projectId, ex.Message); }
        }
        return NoContent();
    }

    /// Re-syncs all existing SQL chunks of one project into Qdrant.
    [HttpPost("{projectId:int}/qdrant/sync")]
    public async Task<ActionResult<QdrantSyncResultDto>> SyncToQdrant(int projectId, CancellationToken ct)
    {
        if (await projects.GetAsync(projectId) is null)
            return NotFoundError($"Project {projectId} was not found.");
        if (!qdrant.IsEnabled)
            return ConflictError("Qdrant is disabled (Qdrant:Enabled=false). Enable Qdrant in configuration before syncing.");
        return await qdrantSync.SyncProjectAsync(projectId, ct);
    }

    private static string? Normalize(ProjectUpsertDto d)
    {
        d.ProjectCode = d.ProjectCode.Trim().ToUpperInvariant();
        d.ProjectName = d.ProjectName.Trim();
        d.BaseUrl = d.BaseUrl.Trim().TrimEnd('/');
        d.LoginUrl = Clean(d.LoginUrl);
        d.TestUsername = Clean(d.TestUsername);
        d.AuthStorageStatePath = Clean(d.AuthStorageStatePath);
        if (d.LoginUrl != null && !Uri.TryCreate(d.LoginUrl, UriKind.Absolute, out _)) return "Login URL must be an absolute http(s) URL.";
        return null;
    }

    private void Decorate(ProjectDto p)
    {
        p.EffectiveAuthStatePath = string.IsNullOrWhiteSpace(p.AuthStorageStatePath) ? $"auth/{p.ProjectCode}-auth.json" : p.AuthStorageStatePath!;
        var abs = Path.IsPathRooted(p.EffectiveAuthStatePath) ? p.EffectiveAuthStatePath : Path.Combine(env.ContentRootPath, p.EffectiveAuthStatePath);
        p.AuthStateExists = System.IO.File.Exists(abs);
    }
}
