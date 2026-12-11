using Microsoft.AspNetCore.Mvc;
using Tars.Api.Data;
using Tars.Api.Models;
using Tars.Api.Services;
using Tars.Api.Services.Brd;

namespace Tars.Api.Controllers;

public sealed class ModulesController(
    ModuleRepository modules,
    ProjectRepository projects,
    RagDocumentService rag,
    BrdUploadRepository uploads,
    DocumentFileRepository files,
    QdrantVectorService qdrant,
    QdrantSyncService qdrantSync,
    ProjectSearchMetaCache searchMeta,
    ILogger<ModulesController> log) : ApiControllerBase
{
    [HttpGet("api/projects/{projectId:int}/brd-uploads")]
    public async Task<ActionResult<List<BrdUploadLogDto>>> GetUploads(int projectId, [FromQuery] int? moduleId)
    {
        if (await projects.GetAsync(projectId) is null) return NotFoundError($"Project {projectId} was not found.");
        return await uploads.ListAsync(projectId, moduleId);
    }

    [HttpGet("api/projects/{projectId:int}/modules")]
    public async Task<ActionResult<List<ProjectModule>>> GetByProject(int projectId)
    {
        if (await projects.GetAsync(projectId) is null) return NotFoundError($"Project {projectId} was not found.");
        var list = await modules.GetByProjectAsync(projectId);
        var stored = await files.ListAsync(projectId);
        var all = await modules.GetDocumentsAsync(projectId);
        foreach (var d in all) d.HasFile = d.FileName is not null && stored.ContainsKey((d.ModuleId, d.FileName.ToLowerInvariant()));
        var docs = all.ToLookup(d => d.ModuleId);
        foreach (var m in list) m.Documents = docs[m.ModuleId].ToList();
        return list;
    }

    /// Removes one document (all its chunks) from a module; the module and its other documents stay (spec knowledge-accuracy.md AC-2).
    [HttpDelete("api/modules/{moduleId:int}/documents")]
    public async Task<IActionResult> RemoveDocument(int moduleId, [FromQuery] string? fileName, CancellationToken ct)
    {
        var module = await modules.GetAsync(moduleId);
        if (module is null) return NotFoundError($"Module {moduleId} was not found.");
        if (string.IsNullOrWhiteSpace(fileName)) return BadRequestError("Say which document to remove (fileName).");
        var storedNames = qdrant.IsEnabled ? await modules.GetMatchingDocumentNamesAsync(moduleId, fileName) : [];
        if (!await modules.RemoveDocumentAsync(moduleId, fileName))
            return NotFoundError($"Module {moduleId} has no document named '{fileName}'.");
        searchMeta.InvalidateModule(moduleId, module.ProjectId);
        if (qdrant.IsEnabled)
        {
            var targets = storedNames.Count > 0 ? storedNames : [fileName];
            if (!targets.Contains(fileName, StringComparer.Ordinal)) targets.Add(fileName);
            foreach (var name in targets)
            {
                try { await qdrant.DeleteByDocumentAsync(moduleId, name, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                { log.LogWarning("Qdrant delete for document '{File}' (module {Module}) failed ({Msg}).", name, moduleId, ex.Message); }
            }
        }
        log.LogInformation("Removed document '{File}' from module {Module}", fileName, moduleId);
        return NoContent();
    }

    [HttpPost("api/projects/{projectId:int}/modules")]
    public async Task<ActionResult<ProjectModule>> Create(int projectId, ModuleUpsertDto dto)
    {
        if (await projects.GetAsync(projectId) is null) return NotFoundError($"Project {projectId} was not found.");
        var route = NormalizeRoute(dto.RoutePattern);
        var existing = await modules.GetByProjectAsync(projectId);
        if (existing.Any(m => m.ModuleName.Equals(dto.ModuleName.Trim(), StringComparison.OrdinalIgnoreCase)))
            return ConflictError($"A module named '{dto.ModuleName.Trim()}' already exists in this project.");
        var id = await modules.CreateAsync(projectId, dto.ModuleName.Trim(), route);
        return StatusCode(StatusCodes.Status201Created, await modules.GetAsync(id));
    }

    [HttpPut("api/projects/{projectId:int}/modules/{moduleId:int}")]
    public async Task<ActionResult<ProjectModule>> Update(int projectId, int moduleId, ModuleUpsertDto dto, CancellationToken ct)
    {
        var before = await modules.GetAsync(moduleId);
        var nextName = dto.ModuleName.Trim();
        if (!await modules.UpdateAsync(projectId, moduleId, nextName, NormalizeRoute(dto.RoutePattern)))
            return NotFoundError($"Module {moduleId} was not found in project {projectId}.");
        if (before is not null && !string.Equals(before.ModuleName, nextName, StringComparison.Ordinal))
        {
            searchMeta.InvalidateModule(moduleId, projectId);
            if (qdrant.IsEnabled)
            {
                try { await qdrant.UpdateModuleNameAsync(moduleId, nextName, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                { log.LogWarning("Qdrant moduleName update for module {Module} failed ({Msg}).", moduleId, ex.Message); }
            }
        }
        return (await modules.GetAsync(moduleId))!;
    }

    [HttpDelete("api/projects/{projectId:int}/modules/{moduleId:int}")]
    public async Task<IActionResult> Delete(int projectId, int moduleId, CancellationToken ct)
    {
        if (!await modules.DeleteAsync(projectId, moduleId))
            return NotFoundError($"Module {moduleId} was not found in project {projectId}.");
        searchMeta.InvalidateModule(moduleId, projectId);
        if (qdrant.IsEnabled)
        {
            try { await qdrant.DeleteByModuleAsync(moduleId, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            { log.LogWarning("Qdrant delete for module {Module} failed ({Msg}).", moduleId, ex.Message); }
        }
        return NoContent();
    }

    /// Re-syncs all existing SQL chunks into Qdrant (backfill / repair).
    [HttpPost("api/modules/qdrant/sync")]
    public async Task<ActionResult<QdrantSyncResultDto>> SyncAllToQdrant(CancellationToken ct)
    {
        if (!qdrant.IsEnabled)
            return ConflictError("Qdrant is disabled (Qdrant:Enabled=false). Enable Qdrant in configuration before syncing.");
        return await qdrantSync.SyncAllAsync(ct);
    }

    /// Re-indexes all stored documents of a project from dbo.ModuleDocumentFiles (extracting images & refreshing Qdrant).
    [HttpPost("api/projects/{projectId:int}/reindex-documents")]
    public async Task<ActionResult<ReindexDocumentsResultDto>> ReindexProjectDocuments(int projectId, CancellationToken ct)
    {
        if (await projects.GetAsync(projectId) is null) return NotFoundError($"Project {projectId} was not found.");
        var targets = await files.ListProjectFilesAsync(projectId);
        return await ReindexTargetsAsync(targets, ct);
    }

    /// Re-indexes all stored documents of one module from dbo.ModuleDocumentFiles (extracting images & refreshing Qdrant).
    [HttpPost("api/modules/{moduleId:int}/reindex-documents")]
    public async Task<ActionResult<ReindexDocumentsResultDto>> ReindexModuleDocuments(int moduleId, CancellationToken ct)
    {
        if (await modules.GetAsync(moduleId) is null) return NotFoundError($"Module {moduleId} was not found.");
        var names = await files.ListModuleFilesAsync(moduleId);
        return await ReindexTargetsAsync(names.Select(f => (moduleId, f)), ct);
    }

    private async Task<ReindexDocumentsResultDto> ReindexTargetsAsync(IEnumerable<(int ModuleId, string FileName)> targets, CancellationToken ct)
    {
        var reindexed = 0;
        var totalChunks = 0;
        var totalImages = 0;
        var warnings = new List<string>();
        foreach (var (modId, fileName) in targets)
        {
            var stored = await files.GetAsync(modId, fileName);
            if (stored is null)
            {
                warnings.Add($"Module {modId} '{fileName}': stored bytes missing.");
                continue;
            }
            try
            {
                var res = await rag.IndexAsync(modId, stored.FileName, stored.Content, ct);
                reindexed++;
                totalChunks += res.ChunkCount;
                totalImages += res.ImagesExtracted;
                foreach (var w in res.Warnings) warnings.Add($"Module {modId} '{fileName}': {w}");
                try { await uploads.AddIndexedAsync(res, stored.SizeBytes); }
                catch (Exception ex) { log.LogWarning("Upload log write failed during reindex for module {Module}: {Msg}", modId, ex.Message); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                warnings.Add($"Module {modId} '{fileName}': {ex.Message}");
                log.LogWarning("Reindex failed for module {Module} '{File}': {Msg}", modId, fileName, ex.Message);
            }
        }
        return new ReindexDocumentsResultDto(reindexed, totalChunks, totalImages, warnings);
    }

    [HttpPost("api/modules/{moduleId:int}/brd")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(30_000_000)]
    public async Task<ActionResult<BrdUploadResultDto>> UploadBrd(int moduleId, IFormFile file, CancellationToken ct)
    {
        if (await modules.GetAsync(moduleId) is null) return NotFoundError($"Module {moduleId} was not found.");
        if (file is null || file.Length == 0) return BadRequestError("Choose a .pdf, .docx, .md or .txt file to upload.");
        var fileName = Path.GetFileName(file.FileName);
        // The file name identifies the document inside the module (same name = replace), stored in a 255-character column.
        if (fileName.Length > 255) return await Rejected(moduleId, fileName, file.Length, "The file name is longer than 255 characters. Rename the file and upload again.");
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!RagDocumentService.AllowedExtensions.Contains(ext))
            return await Rejected(moduleId, fileName, file.Length, $"'{ext}' files are not supported. Use .pdf, .docx, .md or .txt.");

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        BrdUploadResultDto result;
        try { result = await rag.IndexAsync(moduleId, fileName, ms.ToArray(), ct); }
        catch (BrdReadException ex) { return await Rejected(moduleId, fileName, file.Length, ex.Message); }
        catch (InvalidOperationException ex) { return await Rejected(moduleId, fileName, file.Length, ex.Message); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return await Rejected(moduleId, fileName, file.Length, $"Could not read the document: {ex.Message}"); }

        try { await uploads.AddIndexedAsync(result, file.Length); }
        catch (Exception ex) { log.LogWarning("Upload log write failed for module {Module}: {Msg}", moduleId, ex.Message); }
        return result;
    }

    /// Logs a rejected upload (the log must never hide the original error) and returns the 400.
    private async Task<ObjectResult> Rejected(int moduleId, string fileName, long size, string error)
    {
        try { await uploads.AddFailedAsync(moduleId, fileName, size, error); }
        catch (Exception ex) { log.LogWarning("Upload log write failed for module {Module}: {Msg}", moduleId, ex.Message); }
        return BadRequestError(error);
    }

    [HttpGet("api/modules/{moduleId:int}/chunks")]
    public async Task<ActionResult<List<ChunkDto>>> GetChunks(int moduleId)
    {
        if (await modules.GetAsync(moduleId) is null) return NotFoundError($"Module {moduleId} was not found.");
        return (await modules.GetChunkSummariesAsync(moduleId))
            .Select(c => new ChunkDto(c.ChunkId, c.ChunkIndex, c.SectionTitle, c.ChunkText,
                c.ChunkText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length, c.StartPage, c.EndPage, c.DocumentName))
            .ToList();
    }

    private static string NormalizeRoute(string route) => "/" + route.Trim().Trim('/');
}
