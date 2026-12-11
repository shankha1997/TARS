using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Tars.Api.Data;
using Tars.Api.Services;

namespace Tars.Api.Controllers;

/// Serves an original uploaded document or extracted document image through short-lived signed links.
[Route("api/hrms/documents")]
public sealed class HrmsDocumentsController(DocumentLinkService links, DocumentFileRepository files, DocumentImageRepository images,
                                            ModuleRepository modules, ProjectRepository projects, ILogger<HrmsDocumentsController> log) : ApiControllerBase
{
    public const string ImageRateLimitPolicy = "doc-images";

    [HttpGet("{token}")]
    [EnableRateLimiting(KnowledgeController.RateLimitPolicy)]
    public async Task<IActionResult> Download(string token, CancellationToken ct)
    {
        var check = links.Verify(token, DateTimeOffset.UtcNow, out var link);
        if (check == DocumentLinkService.Check.Expired)
            return StatusCode(StatusCodes.Status410Gone, new ApiError("This download link has expired. Ask the help assistant for the document again."));
        if (check != DocumentLinkService.Check.Valid || link is null) return NotFoundError("This download link is not valid.");

        var module = await modules.GetAsync(link.ModuleId);
        var project = module is null ? null : await projects.GetAsync(module.ProjectId);
        if (module is null || project is null || module.ProjectId != link.ProjectId || !project.IsActive) return NotFoundError("This document is no longer available.");

        var file = await files.GetAsync(link.ModuleId, link.FileName);
        if (file is null) return NotFoundError("This document is no longer available.");
        log.LogInformation("Document '{File}' of module {Module} downloaded through a help-assistant link", file.FileName, file.ModuleId);
        Response.Headers.CacheControl = "private, no-store";
        // Inline so a PDF opens in the browser's viewer; the file name makes Save keep the original name.
        Response.Headers.ContentDisposition = new System.Net.Mime.ContentDisposition { Inline = true, FileName = file.FileName }.ToString();
        return File(file.Content, file.ContentType);
    }

    [HttpGet("/api/hrms/doc-images/{token}")]
    [EnableRateLimiting(ImageRateLimitPolicy)]
    public async Task<IActionResult> DownloadImage(string token, CancellationToken ct)
    {
        var check = links.VerifyImageToken(token, DateTimeOffset.UtcNow, out var link);
        if (check == DocumentLinkService.Check.Expired)
            return StatusCode(StatusCodes.Status410Gone, new ApiError("This image link has expired. Ask the help assistant again to refresh it."));
        if (check != DocumentLinkService.Check.Valid || link is null) return NotFoundError("This image link is not valid.");

        var module = await modules.GetAsync(link.ModuleId);
        var project = module is null ? null : await projects.GetAsync(module.ProjectId);
        if (module is null || project is null || module.ProjectId != link.ProjectId || !project.IsActive)
            return NotFoundError("This image is no longer available.");

        var image = await images.GetBinaryAsync(link.ImageId);
        if (image is null || image.ModuleId != link.ModuleId) return NotFoundError("This image is no longer available.");
        Response.Headers.CacheControl = "private, max-age=900";
        return File(image.Content, image.ContentType);
    }
}
