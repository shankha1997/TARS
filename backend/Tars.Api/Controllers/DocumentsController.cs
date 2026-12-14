using Microsoft.AspNetCore.Mvc;
using Tars.Application.Common;
using Tars.Application.DTOs.Documents;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;
using Tars.Application.Services;
using Tars.Domain.Exceptions;

namespace Tars.Api.Controllers;

/// <summary>Project-scoped document upload, inspection, re-indexing, and deletion (independent of modules).</summary>
public sealed class DocumentsController(
    IModuleRepository modules,
    IProjectRepository projects,
    IRagDocumentService rag,
    IBrdUploadRepository uploads,
    IDocumentFileRepository files,
    IDocumentImageRepository docImages,
    IDocumentLinkService links,
    IQdrantVectorService qdrant,
    IProjectSearchMetaCache searchMeta,
    ILogger<DocumentsController> log) : ApiControllerBase
{
    public const int MaxBatchFiles = 50;
    public const long MaxSingleFileBytes = 30_000_000;
    private const long MaxBatchBodyBytes = 1_500_000_000L;

    [HttpGet("api/projects/{projectId:int}/documents")]
    public async Task<ActionResult<List<ModuleDocumentDto>>> GetDocuments(int projectId)
    {
        if (await projects.GetAsync(projectId) is null)
            return NotFoundError($"Project {projectId} was not found.");

        var docs = await modules.GetDocumentsAsync(projectId);
        var stored = await files.ListAsync(projectId);
        foreach (var d in docs)
            d.HasFile = d.FileName is not null && stored.ContainsKey((d.ModuleId, d.FileName.ToLowerInvariant()));
        return docs;
    }

    [HttpPost("api/projects/{projectId:int}/documents")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxSingleFileBytes)]
    public async Task<ActionResult<BrdUploadResultDto>> UploadDocument(int projectId, IFormFile file, CancellationToken ct)
    {
        if (await projects.GetAsync(projectId) is null)
            return NotFoundError($"Project {projectId} was not found.");

        var containerId = await modules.GetOrCreateDefaultModuleIdAsync(projectId);
        if (file is null || file.Length == 0)
            return BadRequestError("Choose a .pdf, .docx, .md or .txt file to upload.");

        var (result, error) = await IndexSingleFileAsync(projectId, containerId, file, ct);
        return result is not null ? result : BadRequestError(error ?? "Upload failed.");
    }

    /// <summary>Uploads and indexes up to 50 SOP/BRD/PRD/manual files in a single batch (max 30 MB per file).</summary>
    [HttpPost("api/projects/{projectId:int}/documents/batch")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxBatchBodyBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxBatchBodyBytes, ValueCountLimit = 200)]
    public async Task<ActionResult<BatchBrdUploadResultDto>> UploadDocumentsBatch(
        int projectId, [FromForm(Name = "files")] List<IFormFile>? files, CancellationToken ct)
    {
        if (await projects.GetAsync(projectId) is null)
            return NotFoundError($"Project {projectId} was not found.");

        var incoming = files is { Count: > 0 }
            ? files
            : (Request.HasFormContentType ? Request.Form.Files.ToList() : []);

        if (incoming.Count == 0)
            return BadRequestError($"Choose up to {MaxBatchFiles} .pdf, .docx, .md or .txt files to upload.");

        if (incoming.Count > MaxBatchFiles)
            return BadRequestError($"Upper limit is {MaxBatchFiles} files per upload (received {incoming.Count}).");

        var containerId = await modules.GetOrCreateDefaultModuleIdAsync(projectId);
        var results = new List<BrdUploadResultDto>(incoming.Count);
        var errors = new List<BatchUploadErrorDto>();

        foreach (var file in incoming)
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(file?.FileName ?? "unknown");
            if (file is null || file.Length == 0)
            {
                errors.Add(new BatchUploadErrorDto(name, "File is empty."));
                continue;
            }
            var (res, err) = await IndexSingleFileAsync(projectId, containerId, file, ct);
            if (res is not null) results.Add(res);
            else errors.Add(new BatchUploadErrorDto(name, err ?? "Upload failed."));
        }

        return new BatchBrdUploadResultDto(
            TotalFiles: incoming.Count,
            UploadedCount: results.Count,
            FailedCount: errors.Count,
            TotalChunks: results.Sum(r => r.ChunkCount),
            TotalImages: results.Sum(r => r.ImagesExtracted),
            Results: results,
            Errors: errors);
    }

    private async Task<(BrdUploadResultDto? Result, string? Error)> IndexSingleFileAsync(
        int projectId, int containerId, IFormFile file, CancellationToken ct)
    {
        var fileName = Path.GetFileName(file.FileName);
        if (string.IsNullOrWhiteSpace(fileName))
            return (null, "File name is missing.");

        if (fileName.Length > 255)
        {
            const string lenErr = "The file name is longer than 255 characters. Rename the file and upload again.";
            await RecordFailedUploadAsync(containerId, fileName, file.Length, lenErr);
            return (null, lenErr);
        }

        if (file.Length > MaxSingleFileBytes)
        {
            var sizeErr = $"'{fileName}' exceeds the 30 MB per-file limit.";
            await RecordFailedUploadAsync(containerId, fileName, file.Length, sizeErr);
            return (null, sizeErr);
        }

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!RagDocumentService.AllowedExtensions.Contains(ext))
        {
            var extErr = $"'{ext}' files are not supported. Use .pdf, .docx, .md or .txt.";
            await RecordFailedUploadAsync(containerId, fileName, file.Length, extErr);
            return (null, extErr);
        }

        var priorIds = await modules.FindProjectDocumentModuleIdsAsync(projectId, fileName);
        foreach (var mid in priorIds.Where(id => id != containerId))
        {
            await modules.RemoveDocumentAsync(mid, fileName);
            if (await qdrant.IsConfiguredAsync(ct))
            {
                try { await qdrant.DeleteByDocumentAsync(mid, fileName, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                { log.LogWarning("Qdrant cleanup for prior copy of '{File}' in project {Project} failed ({Msg}).", fileName, projectId, ex.Message); }
            }
        }

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        BrdUploadResultDto result;
        try { result = await rag.IndexAsync(containerId, fileName, ms.ToArray(), ct); }
        catch (BrdReadException ex) { await RecordFailedUploadAsync(containerId, fileName, file.Length, ex.Message); return (null, ex.Message); }
        catch (InvalidOperationException ex) { await RecordFailedUploadAsync(containerId, fileName, file.Length, ex.Message); return (null, ex.Message); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var msg = $"Could not read the document: {ex.Message}";
            await RecordFailedUploadAsync(containerId, fileName, file.Length, msg);
            return (null, msg);
        }

        try { await uploads.AddIndexedAsync(result, file.Length); }
        catch (Exception ex) { log.LogWarning("Upload log write failed for project {Project}: {Msg}", projectId, ex.Message); }
        return (result, null);
    }

    [HttpDelete("api/projects/{projectId:int}/documents")]
    public async Task<IActionResult> RemoveDocument(int projectId, [FromQuery] string? fileName, CancellationToken ct)
    {
        if (await projects.GetAsync(projectId) is null)
            return NotFoundError($"Project {projectId} was not found.");
        if (string.IsNullOrWhiteSpace(fileName))
            return BadRequestError("Specify which document to remove (fileName).");

        var targetName = fileName.Trim();
        var owningModules = await modules.FindProjectDocumentModuleIdsAsync(projectId, targetName);
        if (!await modules.RemoveProjectDocumentAsync(projectId, targetName))
            return NotFoundError($"Project {projectId} has no document named '{targetName}'.");

        foreach (var mid in owningModules)
            searchMeta.InvalidateModule(mid, projectId);
        searchMeta.InvalidateProject(projectId);

        if (await qdrant.IsConfiguredAsync(ct))
        {
            try { await qdrant.DeleteByProjectDocumentAsync(projectId, targetName, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            { log.LogWarning("Qdrant delete for document '{File}' (project {Project}) failed ({Msg}).", targetName, projectId, ex.Message); }
        }

        log.LogInformation("Removed document '{File}' from project {Project}", targetName, projectId);
        return NoContent();
    }

    [HttpGet("api/projects/{projectId:int}/chunks")]
    public async Task<ActionResult<List<ChunkDto>>> GetChunks(int projectId, [FromQuery] string? documentName)
    {
        if (await projects.GetAsync(projectId) is null)
            return NotFoundError($"Project {projectId} was not found.");

        return (await modules.GetProjectChunksFilteredAsync(projectId, documentName))
            .Select(c => new ChunkDto(
                c.ChunkId,
                c.ChunkIndex,
                c.SectionTitle,
                c.ChunkText,
                c.ChunkText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length,
                c.StartPage,
                c.EndPage,
                c.DocumentName,
                DocumentHelper.ParseImageIds(c.ImageIdsJson).Count))
            .ToList();
    }

    [HttpGet("api/projects/{projectId:int}/images")]
    public async Task<ActionResult<List<ModuleImageDto>>> GetImages(int projectId, [FromQuery] string? documentName)
    {
        if (await projects.GetAsync(projectId) is null)
            return NotFoundError($"Project {projectId} was not found.");

        var exp = DateTimeOffset.UtcNow + DocumentLinkDefaults.ImageLifetime;
        return (await docImages.GetByProjectAsync(projectId, documentName))
            .Select(img => new ModuleImageDto(
                img.ImageId,
                img.DocumentName,
                img.PageNumber,
                img.FigureOrder,
                img.SectionTitle,
                img.Caption,
                img.Width,
                img.Height,
                links.CreateImageUrl(projectId, img.ModuleId, img.ImageId, exp)))
            .ToList();
    }

    [HttpGet("api/projects/{projectId:int}/uploads")]
    [HttpGet("api/projects/{projectId:int}/brd-uploads")]
    public async Task<ActionResult<List<BrdUploadLogDto>>> GetUploads(int projectId)
    {
        if (await projects.GetAsync(projectId) is null)
            return NotFoundError($"Project {projectId} was not found.");
        return await uploads.ListAsync(projectId, null);
    }

    [HttpPost("api/projects/{projectId:int}/reindex-documents")]
    public async Task<ActionResult<ReindexDocumentsResultDto>> ReindexDocuments(int projectId, [FromQuery] string? fileName, CancellationToken ct)
    {
        if (await projects.GetAsync(projectId) is null)
            return NotFoundError($"Project {projectId} was not found.");

        var targets = await files.ListProjectFilesAsync(projectId);
        if (!string.IsNullOrWhiteSpace(fileName))
        {
            var filter = fileName.Trim();
            targets = targets.Where(t => string.Equals(t.FileName, filter, StringComparison.OrdinalIgnoreCase)).ToList();
            if (targets.Count == 0)
                return NotFoundError($"Stored binary for '{filter}' was not found in project {projectId}.");
        }

        var reindexed = 0;
        var totalChunks = 0;
        var totalImages = 0;
        var warnings = new List<string>();
        foreach (var (modId, name) in targets)
        {
            var stored = await files.GetAsync(modId, name);
            if (stored is null)
            {
                warnings.Add($"'{name}': stored bytes missing.");
                continue;
            }
            try
            {
                var res = await rag.IndexAsync(modId, stored.FileName, stored.Content, ct);
                reindexed++;
                totalChunks += res.ChunkCount;
                totalImages += res.ImagesExtracted;
                foreach (var w in res.Warnings) warnings.Add($"'{name}': {w}");
                try { await uploads.AddIndexedAsync(res, stored.SizeBytes); }
                catch (Exception ex) { log.LogWarning("Upload log write failed during reindex for '{File}': {Msg}", name, ex.Message); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                warnings.Add($"'{name}': {ex.Message}");
                log.LogWarning("Reindex failed for project {Project} '{File}': {Msg}", projectId, name, ex.Message);
            }
        }
        return new ReindexDocumentsResultDto(reindexed, totalChunks, totalImages, warnings);
    }

    private async Task RecordFailedUploadAsync(int containerId, string fileName, long size, string error)
    {
        try { await uploads.AddFailedAsync(containerId, fileName, size, error); }
        catch (Exception ex) { log.LogWarning("Upload log write failed for container {Container}: {Msg}", containerId, ex.Message); }
    }
}
