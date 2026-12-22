using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Tars.Api.Middleware;
using Tars.Application.Common;
using Tars.Application.DTOs.Chat;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Domain.Entities;
using Tars.Domain.Enums;
using Tars.Domain.Exceptions;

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
    INarrationService narration,
    IOptions<AppOptions> appOptions,
    ILogger<ProjectChatbotController> logger) : ApiControllerBase
{
    public const string ChatRateLimitPolicy = "chatbot";
    public const string ImageRateLimitPolicy = "doc-images";

    /// <summary>Ask a question and receive the grounded answer as Server-Sent Events, with optional speech.</summary>
    /// <remarks>
    /// Events: status, delta, step, images, sources, reset, then done (the full answer) or error.
    /// With "voice": true a grounded answer is followed by audio (MP3 as base64 with step timings) or audio_error.
    /// Read until the stream closes.
    /// </remarks>
    [HttpPost("projects/{projectCode}/chat/stream")]
    [EnableRateLimiting(ChatRateLimitPolicy)]
    [RequestSizeLimit(128_000)]
    [Produces("text/event-stream", "application/json")]
    [ApiExplorerSettings(IgnoreApi = false)]
    [ProducesResponseType(typeof(ChatResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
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

        async Task SendAudioAsync(ChatResponseDto answer)
        {
            NarrationDto audio;
            try
            {
                audio = await narration.NarrateAsync(answer.SessionId, answer.MessageId, ct);
            }
            catch (DomainException ex)
            {
                // The text answer already arrived; a voice problem must not turn it into an error.
                await Send("audio_error", new ApiError(ex.Message));
                return;
            }
            await Send("audio", audio);
        }

        try
        {
            var answer = await chatRag.AskAsync(project!, dto, source, ct, e => Send(e.Type, e.Data));
            await Send("done", answer);
            if (dto.Voice && answer.InScope) await SendAudioAsync(answer);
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

        var isPlaygroundHeader = string.Equals(Request.Headers["X-Tars-Playground"].FirstOrDefault(), "1", StringComparison.Ordinal)
            && StudioAccessMiddleware.IsAllowed(HttpContext, appOptions.Value);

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
