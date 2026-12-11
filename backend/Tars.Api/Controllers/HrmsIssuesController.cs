using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Tars.Api.Data;
using Tars.Api.Models;
using Tars.Api.Services;
using Tars.Api.Workers;

namespace Tars.Api.Controllers;

/// Public intake endpoint called by the HRMS "Report Issue" widget.
[Route("api/hrms/issues")]
public sealed class HrmsIssuesController(
    ProjectRepository projects, ModuleRepository modules, TicketRepository tickets, TicketJobQueue queue,
    HmacTokenService links, ReporterTokenService reporterTokens, Microsoft.Extensions.Options.IOptions<AppOptions> app,
    IWebHostEnvironment env, ILogger<HrmsIssuesController> log) : ApiControllerBase
{
    private const int MaxScreenshotBytes = 10 * 1024 * 1024;

    /// Module names + route patterns for the report form's "Not this page? Change" picker. Names and routes only.
    [HttpGet("/api/hrms/modules")]
    [ProducesResponseType(typeof(List<HrmsModuleDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Modules([FromQuery] string? projectCode)
    {
        if (string.IsNullOrWhiteSpace(projectCode)) return BadRequestError("projectCode is required.");
        var project = await projects.GetByCodeAsync(projectCode.Trim());
        if (project is null) return NotFoundError($"Project '{projectCode}' is not registered.");
        if (!project.IsActive) return ConflictError($"Project '{project.ProjectCode}' is inactive.");
        var list = (await modules.GetByProjectAsync(project.ProjectId))
            .Select(m => new HrmsModuleDto(m.ModuleName, m.RoutePattern)).ToList();
        return Ok(list);
    }

    [HttpPost]
    [RequestSizeLimit(30_000_000)]   // 10 MB screenshot (≈13.4 MB as base64) + 4 MB storage snapshot + calls/journey
    [ProducesResponseType(typeof(HrmsIssueAcceptedDto), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Submit(HrmsIssueDto dto, CancellationToken ct)
    {
        var project = await projects.GetByCodeAsync(dto.ProjectCode.Trim());
        if (project is null)
            return NotFoundError($"Project '{dto.ProjectCode}' is not registered. Create it in Project Master before sending issues.");
        if (!project.IsActive)
            return ConflictError($"Project '{project.ProjectCode}' is inactive. Re-activate it in Project Master to accept issues.");

        string? screenshot;
        try { screenshot = await SaveScreenshotAsync(dto.ScreenshotBase64, ct); }
        catch (InvalidOperationException ex) { return BadRequestError(ex.Message); }

        var routePath = Clean(dto.RoutePath) ?? ModuleRepository.NormalizePath(dto.PageUrl);
        var module = await modules.MatchAsync(project.ProjectId, routePath, dto.ModuleName);
        var draft = new SupportTicket
        {
            ProjectId = project.ProjectId,
            ModuleId = module?.ModuleId,
            ModuleName = module?.ModuleName ?? Clean(dto.ModuleName),
            RoutePath = routePath,
            PageUrl = Clean(dto.PageUrl),
            ReporterEmail = Clean(dto.ReporterEmail),
            ReporterRole = Clean(dto.ReporterRole),
            Description = dto.Description.Trim(),
            UserScreenshotPath = screenshot,
            ConsoleErrorsJson = dto.ConsoleErrors is { Count: > 0 }
                ? JsonSerializer.Serialize(dto.ConsoleErrors.TakeLast(50).Select(e => e.Length > 2000 ? e[..2000] : e), JsonDefaults.Web) : null,
            RecentApiCallsJson = dto.RecentApiCalls is { Count: > 0 }
                ? JsonSerializer.Serialize(dto.RecentApiCalls.TakeLast(10), JsonDefaults.Web) : null,
            PageContextJson = dto.PageContext?.Sanitized() is { } ctx ? JsonSerializer.Serialize(ctx, JsonDefaults.Web) : null,
            UserJourneyJson = JourneyEventDto.Sanitize(dto.UserJourney) is { } journey ? JsonSerializer.Serialize(journey, JsonDefaults.Web) : null,
            Status = TicketStatus.New
        };
        var tokenNote = reporterTokens.Attach(draft, dto.AuthToken, dto.AuthTokenStorageKey, dto.AuthTokenStorage,
                                              dto.AuthStorageSnapshot, dto.RecentApiCalls);
        if (string.IsNullOrWhiteSpace(draft.ReporterEmail) && ReporterTokenService.FindEmailInSnapshot(dto.AuthStorageSnapshot) is { } profileEmail)
        {
            draft.ReporterEmail = profileEmail;
            log.LogInformation("Reporter email not sent by the widget; using the email from the HRMS session profile.");
        }
        else if (string.IsNullOrWhiteSpace(draft.ReporterEmail))
            log.LogWarning("Issue from {Project} has no reporter email — bind [reporterEmail] on the HRMS widget so reporters get updates.", project.ProjectCode);
        // Mask only after the token was read from the captured calls.
        if (app.Value.MaskAuthHeadersInCurl && dto.RecentApiCalls is { Count: > 0 })
        {
            foreach (var call in dto.RecentApiCalls) call.Curl = ReporterTokenService.MaskCurl(call.Curl);
            draft.RecentApiCallsJson = JsonSerializer.Serialize(dto.RecentApiCalls.TakeLast(10), JsonDefaults.Web);
        }
        var ticket = await tickets.CreateAsync(draft);

        await queue.EnqueueAsync(new TicketJob(ticket.TicketCode, JobTypes.InitialTriage), ct);
        log.LogInformation("HRMS issue accepted: {Code} for {Project} ({Module}); reporter session: {Session}; storage snapshot: {Snapshot}; journey: {Journey} step(s)",
            ticket.TicketCode, project.ProjectCode, ticket.ModuleName ?? "unmatched",
            tokenNote ?? (ticket.ReporterAuthTokenEnc != null ? $"stored ({ticket.ReporterAuthTokenStorage})" : "none"),
            dto.AuthStorageSnapshot is null ? "not sent" : $"{dto.AuthStorageSnapshot.LocalStorage?.Count ?? 0}/{dto.AuthStorageSnapshot.SessionStorage?.Count ?? 0} keys",
            dto.UserJourney?.Count ?? 0);
        var tracking = links.TrackingLink(ticket.TicketCode);
        return Accepted(tracking, new HrmsIssueAcceptedDto(ticket.TicketId, ticket.TicketCode, ticket.Status, tracking));
    }

    private async Task<string?> SaveScreenshotAsync(string? base64, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(base64)) return null;
        var comma = base64.IndexOf(',');
        var header = comma > 0 ? base64[..comma] : "";
        byte[] bytes;
        try { bytes = Convert.FromBase64String(comma >= 0 ? base64[(comma + 1)..] : base64); }
        catch (FormatException) { throw new InvalidOperationException("screenshotBase64 is not valid base64."); }
        if (bytes.Length > MaxScreenshotBytes) throw new InvalidOperationException("Screenshot exceeds the 10 MB limit.");

        var isPng = bytes.Length > 4 && bytes[0] == 0x89 && bytes[1] == 0x50;
        var isJpeg = bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8;
        if (!isPng && !isJpeg) throw new InvalidOperationException("Screenshot must be a PNG or JPEG image.");

        var dir = Path.Combine(env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"), "screenshots");
        Directory.CreateDirectory(dir);
        var name = $"user_{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid():N}"[..36] + (isJpeg || header.Contains("jpeg") ? ".jpg" : ".png");
        await System.IO.File.WriteAllBytesAsync(Path.Combine(dir, name), bytes, ct);
        return "/screenshots/" + name;
    }
}
