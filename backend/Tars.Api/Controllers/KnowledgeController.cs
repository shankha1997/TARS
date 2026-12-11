using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Tars.Api.Data;
using Tars.Api.Models;
using Tars.Api.Services;

namespace Tars.Api.Controllers;

/// Public process-guide endpoint for the HRMS support window's "Ask a question" tab (spec docs/sdd/specs/process-guide.md).
[Route("api/hrms/knowledge")]
public sealed class KnowledgeController(ProjectRepository projects, KnowledgeService knowledge, ILogger<KnowledgeController> logger) : ApiControllerBase
{
    public const string RateLimitPolicy = "knowledge";

    [HttpPost("ask")]
    [EnableRateLimiting(RateLimitPolicy)]
    [RequestSizeLimit(64_000)]
    [ProducesResponseType(typeof(KnowledgeAnswerDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Ask(KnowledgeAskDto dto, CancellationToken ct)
    {
        var (project, error) = await ResolveAsync(dto);
        if (error is not null) return error;
        return Ok(await knowledge.AskAsync(project!, dto, ct));
    }

    /// Same question as /ask, answered as server-sent events: status → delta/step (live model text) → done (the /ask response).
    /// Validation and lookup errors are normal JSON errors before the stream starts (spec docs/sdd/specs/assistant-streaming.md).
    [HttpPost("ask/stream")]
    [EnableRateLimiting(RateLimitPolicy)]
    [RequestSizeLimit(64_000)]
    [Produces("text/event-stream", "application/json")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> AskStream(KnowledgeAskDto dto, CancellationToken ct)
    {
        var (project, error) = await ResolveAsync(dto);
        if (error is not null) return error;

        Response.StatusCode = StatusCodes.Status200OK;
        Response.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";          // proxies (nginx/IIS ARR) must not hold events back
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        await Response.StartAsync(ct);

        async Task Send(string type, object data)
        {
            await Response.WriteAsync($"event: {type}\ndata: {JsonSerializer.Serialize(data, JsonDefaults.Web)}\n\n", ct);
            await Response.Body.FlushAsync(ct);
        }

        try
        {
            var answer = await knowledge.AskAsync(project!, dto, ct, e => Send(e.Type, e.Data));
            await Send("done", answer);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The user closed the window or left the page: nothing to send.
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Process guide stream for {Project} failed", project!.ProjectCode);
            if (!ct.IsCancellationRequested) await Send("error", new ApiError("Something went wrong while answering. Please try again."));
        }
        return new EmptyResult();
    }

    private async Task<(Project? Project, IActionResult? Error)> ResolveAsync(KnowledgeAskDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Question) || dto.Question.Trim().Length < 3) return (null, BadRequestError("Type a question of at least 3 characters."));
        var project = await projects.GetByCodeAsync(dto.ProjectCode.Trim());
        if (project is null) return (null, NotFoundError($"Project '{dto.ProjectCode}' is not registered in TARS."));
        if (!project.IsActive) return (null, ConflictError($"Project '{project.ProjectCode}' is inactive in TARS."));
        return (project, null);
    }
}
