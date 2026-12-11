using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Tars.Api.Data;
using Tars.Api.Models;
using Tars.Api.Services;

namespace Tars.Api.Controllers;

[Route("api/tickets")]
public sealed class TicketsController(
    TicketRepository tickets, ProjectRepository projects, TeamRepository teams, ModuleRepository modules,
    TicketWorkflowService workflow, HmacTokenService hmac, Workers.TicketJobQueue queue, IOptions<AppOptions> app) : ApiControllerBase
{
    private readonly AppOptions _app = app.Value;

    [HttpGet]
    public async Task<ActionResult<List<TicketSummaryDto>>> GetAll([FromQuery] int? projectId, [FromQuery] string? status) =>
        await tickets.GetSummariesAsync(projectId, Clean(status));

    [HttpGet("{ticketCode}")]
    public async Task<ActionResult<TicketDetailDto>> Get(string ticketCode)
    {
        var t = await tickets.GetAsync(ticketCode.ToUpperInvariant());
        if (t is null) return NotFoundError($"Ticket {ticketCode} was not found.");
        var project = await projects.GetAsync(t.ProjectId);
        var module = t.ModuleId is int mid ? await modules.GetAsync(mid) : null;
        var runs = await tickets.GetRunsAsync(t.TicketId);

        return new TicketDetailDto
        {
            Ticket = t,
            ProjectCode = project?.ProjectCode ?? "",
            ProjectName = project?.ProjectName ?? "",
            ProjectBaseUrl = project?.BaseUrl,
            ModuleRoutePattern = module?.RoutePattern,
            Team = await teams.GetAsync(project?.TeamId),
            UserScreenshotUrl = AssetUrl(t.UserScreenshotPath),
            CapturedHttpStatus = HttpStatusOf(t.ResponsePreview),
            ReproSteps = Parse<List<ReproStep>>(t.ReproPlanJson) ?? new(),
            ConsoleErrors = Parse<List<string>>(t.ConsoleErrorsJson) ?? new(),
            RecentApiCalls = Parse<List<RecentApiCallDto>>(t.RecentApiCallsJson) ?? new(),
            UserJourney = Parse<List<JourneyEventDto>>(t.UserJourneyJson) ?? new(),
            DevVerifyUrl = hmac.DevVerifyLink(t.TicketCode),
            HasReporterToken = !string.IsNullOrEmpty(t.ReporterAuthTokenEnc),
            ReporterTokenUsable = ReporterTokenService.IsUsable(t),
            Runs = runs.Select(r => new VerificationRunDto
            {
                RunId = r.RunId, RunType = r.RunType, Passed = r.Passed, Summary = r.Summary, ConsoleErrors = r.ConsoleErrors,
                ApiCurl = r.ApiCurl, ResponsePreview = r.ResponsePreview, HttpStatus = HttpStatusOf(r.ResponsePreview),
                ScreenshotUrl = AssetUrl(r.ScreenshotPath), ExecutedAt = r.ExecutedAt,
                Steps = (Parse<List<RunStepDto>>(r.StepsJson) ?? new()).Select(s => s with { ScreenshotUrl = AssetUrl(s.ScreenshotUrl) }).ToList()
            }).ToList()
        };
    }

    [HttpPost("{ticketCode}/dev-confirm")]
    public async Task<IActionResult> DevConfirm(string ticketCode, DevConfirmDto dto)
    {
        var t = await tickets.GetAsync(ticketCode.ToUpperInvariant());
        if (t is null) return NotFoundError($"Ticket {ticketCode} was not found.");
        var note = dto.FixNote.ReplaceLineEndings(" ").Trim();
        if (note.Length < 5) return BadRequestError("A one-line note is required.");
        if (dto.Outcome == "notBug")
        {
            // Not a code fault (access, setup, data, usage): close with the developer's note (spec dev-not-a-bug.md).
            if (!TicketWorkflowService.CanDevCloseNotBug(t))
                return ConflictError($"Ticket {t.TicketCode} is {t.Status}; it can be closed as not a code bug only while it waits for a developer (AwaitingFix, NeedsMoreInfo or Escalated).");
            await workflow.DevNotABugAsync(t, dto.DevEmail.Trim(), note);
            return Ok(new { ticketCode = t.TicketCode, status = t.Status, reporterEmailed = TicketWorkflowService.HasReporterEmail(t) });
        }
        if (!dto.IsFixed && dto.Outcome != "fixed") return BadRequestError("Choose an outcome (or tick “Confirmed fixed”) before submitting.");
        if (t.ActionType != TriageTypes.WriteDestructive)
            return ConflictError($"Ticket {t.TicketCode} is not a write/destructive bug; its fix is confirmed by an automatic retest.");
        if (t.Status == TicketStatus.PendingUserConfirm)
            return ConflictError($"Ticket {t.TicketCode} is already waiting for the reporter's confirmation.");
        if (!TicketWorkflowService.CanDevConfirm(t))
            return ConflictError($"Ticket {t.TicketCode} is {t.Status}; a fix can be confirmed only while it is waiting for one (AwaitingFix, NeedsMoreInfo or Escalated).");

        await workflow.DevConfirmAsync(t, dto.DevEmail.Trim(), note);
        return Ok(new { ticketCode = t.TicketCode, status = t.Status, reporterEmailed = TicketWorkflowService.HasReporterEmail(t) });
    }

    /// Support records the reporter's answer (phone, chat, no email on the report). Same effect as the email link
    /// (spec write-bug-confirmation-order AC-4); only after the developer step.
    [HttpPost("{ticketCode}/reporter-confirm")]
    public async Task<IActionResult> ReporterConfirm(string ticketCode, ReporterConfirmDto dto)
    {
        var t = await tickets.GetAsync(ticketCode.ToUpperInvariant());
        if (t is null) return NotFoundError($"Ticket {ticketCode} was not found.");
        var recordedBy = dto.RecordedBy.ReplaceLineEndings(" ").Trim();
        var note = dto.Note.ReplaceLineEndings(" ").Trim();
        if (recordedBy.Length < 3) return BadRequestError("Say who is recording the answer.");
        if (note.Length < 5) return BadRequestError("Add a short note on how the reporter answered.");
        if (t.Status != TicketStatus.PendingUserConfirm)
            return ConflictError(t.ActionType == TriageTypes.WriteDestructive && TicketWorkflowService.DevConfirmableStatuses.Contains(t.Status)
                ? $"Ticket {t.TicketCode} is {t.Status}: the developer must confirm a fix before the reporter's answer can be recorded."
                : $"Ticket {t.TicketCode} is {t.Status}; it is not waiting for the reporter's answer.");

        var status = await workflow.UserConfirmAsync(t, dto.Outcome == "fixed", $"(recorded by {recordedBy} on behalf of the reporter)", note);
        return Ok(new { ticketCode = t.TicketCode, status });
    }

    /// Reporter's 2-click link from email. Returns an HTML page, not JSON.
    [HttpGet("{ticketCode}/user-confirm")]
    [Produces("text/html")]
    public async Task<ContentResult> UserConfirm(string ticketCode, [FromQuery] string? outcome, [FromQuery] string? sig)
    {
        var code = ticketCode.ToUpperInvariant();
        outcome = outcome?.ToLowerInvariant();
        if (outcome is not ("fixed" or "broken") || !hmac.Verify(code, outcome, sig))
            return Page(400, "Link not valid", "This confirmation link is invalid or was modified. Please use the link from your latest email.", "#BE123C", code);
        var t = await tickets.GetAsync(code);
        if (t is null) return Page(404, "Ticket not found", $"{code} does not exist.", "#BE123C", code);
        if (t.Status != TicketStatus.PendingUserConfirm)
            return Page(200, "Already recorded", $"Your response for <b>{code}</b> was already recorded. Current status: <b>{t.Status}</b>.", "#0369A1", code);

        var status = await workflow.UserConfirmAsync(t, outcome == "fixed", "via the email link");
        return status == TicketStatus.Closed
            ? Page(200, "Thanks — ticket closed", $"Glad it works! <b>{code}</b> is now closed.", "#047857", code)
            : Page(200, "Thanks — escalated", $"Sorry it's still broken. <b>{code}</b> was escalated to the Team Lead with full evidence.", "#B45309", code);
    }

    /// Re-runs the full triage + verification with the current logic. Emails are only sent if the outcome changes.
    [HttpPost("{ticketCode}/rerun")]
    public async Task<IActionResult> Rerun(string ticketCode, CancellationToken ct)
    {
        var code = ticketCode.ToUpperInvariant();
        var t = await tickets.GetAsync(code);
        if (t is null) return NotFoundError($"Ticket {ticketCode} was not found.");
        if (t.Status is TicketStatus.New or TicketStatus.Analyzing or TicketStatus.Reproducing or TicketStatus.RetestQueued or TicketStatus.Retesting)
            return ConflictError($"Ticket {code} is already being processed ({t.Status}).");
        if (t.Status == TicketStatus.PendingUserConfirm)
            return ConflictError($"Ticket {code} is waiting for the reporter's confirmation.");
        await queue.EnqueueAsync(new TicketJob(code, JobTypes.Rerun), ct);
        return Accepted(new { ticketCode = code, status = "Queued" });
    }

    [HttpPost("{ticketCode}/simulate-dev-reply")]
    public async Task<ActionResult<SimulateReplyResultDto>> SimulateDevReply(string ticketCode, SimulateReplyDto dto, CancellationToken ct)
    {
        var code = ticketCode.ToUpperInvariant();
        var t = await tickets.GetAsync(code);
        if (t is null) return NotFoundError($"Ticket {ticketCode} was not found.");
        if (t.TriageType != TriageTypes.Bug) return ConflictError("Developer replies apply to bug tickets only.");
        var sender = Clean(dto.SenderEmail) ?? "developer@local";
        var classification = await workflow.HandleDevReplyAsync(code, sender, dto.ReplyText.Trim(), ct);
        return new SimulateReplyResultDto(code, classification, (await tickets.GetAsync(code))!.Status);
    }

    private string? AssetUrl(string? path) => string.IsNullOrEmpty(path) ? null : _app.Api + path;

    private static int? HttpStatusOf(string? preview)
    {
        var m = Regex.Match(preview ?? "", @"^HTTP (\d{3})");
        return m.Success ? int.Parse(m.Groups[1].Value) : null;
    }

    private static T? Parse<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<T>(json, JsonDefaults.Web); } catch { return null; }
    }

    private ContentResult Page(int status, string title, string bodyHtml, string color, string code) => new()
    {
        StatusCode = status,
        ContentType = "text/html; charset=utf-8",
        Content = $$"""
        <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
        <title>{{WebUtility.HtmlEncode(title)}}</title>
        <link href="https://fonts.googleapis.com/css2?family=DM+Sans:wght@400;500;700&family=JetBrains+Mono:wght@500&display=swap" rel="stylesheet"></head>
        <body style="margin:0;min-height:100vh;display:grid;place-items:center;background:#f3f3f3;font-family:'DM Sans',Segoe UI,Arial,sans-serif;color:#1c1c1c">
        <main style="width:min(440px,calc(100vw - 32px));background:#ffffff;border:1px solid #ebebeb;border-radius:16px;box-shadow:0 16px 48px rgba(28,28,28,.14);overflow:hidden">
          <div style="height:4px;background:{{color}}"></div>
          <div style="padding:24px 28px 24px">
            <div style="display:flex;align-items:center;gap:8px;margin-bottom:18px;font-weight:700;font-size:15px;letter-spacing:-.02em">
              <span style="display:inline-grid;place-items:center;width:24px;height:24px;border-radius:7px;background:linear-gradient(135deg,#ef4f5f,#e23744);color:#fff;font-size:13px">T</span>TARS
            </div>
            <div style="font:500 12px 'JetBrains Mono',Consolas,monospace;color:#727272">{{WebUtility.HtmlEncode(code)}}</div>
            <h1 style="font-size:21px;font-weight:700;margin:6px 0 10px;color:{{color}}">{{WebUtility.HtmlEncode(title)}}</h1>
            <p style="margin:0;color:#4f4f4f;line-height:1.6">{{bodyHtml}}</p>
            <a href="{{hmac.TrackingLink(code)}}" style="display:inline-block;margin-top:22px;color:#e23744;font-size:13px;font-weight:600;text-decoration:none">View ticket →</a>
          </div>
        </main></body></html>
        """
    };
}
