using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Tars.Application.Common;
using Tars.Application.DTOs.Chat;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;
using Tars.Domain.Entities;
using Tars.Domain.Enums;

namespace Tars.Api.Controllers;

[Route("api/v1")]
public sealed class ProjectChatbotController(
    IProjectRepository projects,
    IModuleRepository modules,
    IDocumentFileRepository files,
    IDocumentImageRepository images,
    IDocumentLinkService links,
    IProjectKeyService keyService,
    IChatRagService chatRag,
    IAiSettingsService aiSettings,
    IVectorStoreService vectorStore,
    ILogger<ProjectChatbotController> logger) : ApiControllerBase
{
    public const string ChatRateLimitPolicy = "chatbot";
    public const string ImageRateLimitPolicy = "doc-images";

    [HttpPost("projects/{projectCode}/chat")]
    [EnableRateLimiting(ChatRateLimitPolicy)]
    [RequestSizeLimit(128_000)]
    [ProducesResponseType(typeof(ChatResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Chat(string projectCode, ChatRequestDto dto, CancellationToken ct)
    {
        var (project, source, error) = await ResolveAndAuthorizeAsync(projectCode, dto);
        if (error is not null) return error;

        try
        {
            return Ok(await chatRag.AskAsync(project!, dto, source, ct));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFoundError(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequestError(ex.Message);
        }
    }

    [HttpPost("projects/{projectCode}/chat/stream")]
    [EnableRateLimiting(ChatRateLimitPolicy)]
    [RequestSizeLimit(128_000)]
    [Produces("text/event-stream", "application/json")]
    public async Task<IActionResult> ChatStream(string projectCode, ChatRequestDto dto, CancellationToken ct)
    {
        var (project, source, error) = await ResolveAndAuthorizeAsync(projectCode, dto);
        if (error is not null) return error;

        Response.StatusCode = StatusCodes.Status200OK;
        Response.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        await Response.StartAsync(ct);

        async Task Send(string type, object data)
        {
            await Response.WriteAsync($"event: {type}\ndata: {JsonSerializer.Serialize(data, JsonDefaults.Web)}\n\n", ct);
            await Response.Body.FlushAsync(ct);
        }

        try
        {
            var answer = await chatRag.AskAsync(project!, dto, source, ct, e => Send(e.Type, e.Data));
            await Send("done", answer);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Chatbot stream failed for project {Project}", project!.ProjectCode);
            if (!ct.IsCancellationRequested)
                await Send("error", new ApiError(ex is KeyNotFoundException or InvalidOperationException ? ex.Message : "Failed while generating grounded answer."));
        }
        return new EmptyResult();
    }

    [HttpGet("projects/{projectCode}/health")]
    public async Task<ActionResult<ProjectHealthDto>> Health(string projectCode, CancellationToken ct)
    {
        var project = await projects.GetByCodeAsync(projectCode.Trim());
        if (project is null) return NotFoundError($"Project '{projectCode}' was not found.");

        var dto = (await projects.GetDtoAsync(project.ProjectId))!;
        var ai = await aiSettings.GetRuntimeAsync(ct);
        var activeModel = !string.IsNullOrWhiteSpace(project.DefaultModel) ? project.DefaultModel! : ai.DefaultModel;

        var (vectorConnected, extensionEnabled, pointCount, _, _) = await vectorStore.IsConfiguredAsync(ct)
            ? await vectorStore.GetReadOnlyStatusAsync(ct)
            : (false, false, 0L, null, null);

        return Ok(new ProjectHealthDto(
            ProjectId: dto.ProjectId,
            ProjectCode: dto.ProjectCode,
            ProjectName: dto.ProjectName,
            IsActive: dto.IsActive,
            TotalDocuments: dto.DocumentCount,
            TotalChunks: dto.ChunkCount,
            TotalImages: dto.ImageCount,
            ActiveModel: activeModel,
            ActiveAnalysisMode: project.DefaultAnalysisMode,
            VectorProvider: "Supabase pgvector",
            VectorEnabled: vectorStore.IsEnabled,
            VectorConnected: vectorConnected && extensionEnabled,
            VectorPointCount: pointCount));
    }

    [HttpGet("documents/{token}")]
    [EnableRateLimiting(ChatRateLimitPolicy)]
    public async Task<IActionResult> DownloadDocument(string token, CancellationToken ct)
    {
        var check = links.Verify(token, DateTimeOffset.UtcNow, out var link);
        if (check == TokenCheckStatus.Expired)
            return StatusCode(StatusCodes.Status410Gone, new ApiError("This download link has expired. Ask the chatbot again to refresh it."));
        if (check != TokenCheckStatus.Valid || link is null)
            return NotFoundError("This download link is not valid.");

        var module = await modules.GetAsync(link.ModuleId);
        var project = module is null ? null : await projects.GetAsync(module.ProjectId);
        if (module is null || project is null || module.ProjectId != link.ProjectId || !project.IsActive)
            return NotFoundError("This document is no longer available.");

        var file = await files.GetAsync(link.ModuleId, link.FileName);
        if (file is null) return NotFoundError("This document is no longer available.");

        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.ContentDisposition = new System.Net.Mime.ContentDisposition { Inline = true, FileName = file.FileName }.ToString();
        return File(file.Content, file.ContentType);
    }

    [HttpGet("doc-images/{token}")]
    [EnableRateLimiting(ImageRateLimitPolicy)]
    public async Task<IActionResult> DownloadImage(string token, CancellationToken ct)
    {
        var check = links.VerifyImageToken(token, DateTimeOffset.UtcNow, out var link);
        if (check == TokenCheckStatus.Expired)
            return StatusCode(StatusCodes.Status410Gone, new ApiError("This image link has expired. Reload the chat session to refresh it."));
        if (check != TokenCheckStatus.Valid || link is null)
            return NotFoundError("This image link is not valid.");

        var module = await modules.GetAsync(link.ModuleId);
        var project = module is null ? null : await projects.GetAsync(module.ProjectId);
        if (module is null || project is null || module.ProjectId != link.ProjectId || !project.IsActive)
            return NotFoundError("This image is no longer available.");

        var image = await images.GetBinaryAsync(link.ImageId);
        if (image is null || image.ModuleId != link.ModuleId)
            return NotFoundError("This image is no longer available.");

        Response.Headers.CacheControl = "private, max-age=900";
        return File(image.Content, image.ContentType);
    }

    private async Task<(Project? Project, string Source, IActionResult? Error)> ResolveAndAuthorizeAsync(string projectCode, ChatRequestDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Question) || dto.Question.Trim().Length < 2)
            return (null, "Playground", BadRequestError("Question must be at least 2 characters."));

        var project = await projects.GetByCodeAsync(projectCode.Trim());
        if (project is null)
            return (null, "Playground", NotFoundError($"Project '{projectCode}' was not found."));
        if (!project.IsActive)
            return (null, "Playground", ConflictError($"Project '{project.ProjectCode}' is inactive."));

        var apiKeyHeader = Request.Headers["X-Project-Api-Key"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(apiKeyHeader))
        {
            var auth = Request.Headers.Authorization.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                apiKeyHeader = auth["Bearer ".Length..].Trim();
        }

        var isPlaygroundHeader = string.Equals(Request.Headers["X-Tars-Playground"].FirstOrDefault(), "1", StringComparison.Ordinal);

        if (!string.IsNullOrWhiteSpace(apiKeyHeader))
        {
            if (!keyService.Verify(apiKeyHeader, project.ProjectApiKeyHash))
                return (null, "ExternalApi", Fail(StatusCodes.Status401Unauthorized, "Invalid X-Project-Api-Key for this project."));
            return (project, isPlaygroundHeader ? "Playground" : "ExternalApi", null);
        }

        if (isPlaygroundHeader)
            return (project, "Playground", null);

        return (null, "ExternalApi", Fail(StatusCodes.Status401Unauthorized, "Missing X-Project-Api-Key header."));
    }
}
