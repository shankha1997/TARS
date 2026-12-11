using System.Net;
using System.Text.Json;
using Tars.Api.Data;
using Tars.Api.Models;
using Tars.Api.Workers;

namespace Tars.Api.Services;

/// Owns every ticket state transition. Called by the triage worker, the IMAP poller and the API.
public sealed class TicketWorkflowService(
    TicketRepository tickets, ProjectRepository projects, TeamRepository teams, ModuleRepository modules,
    RagDocumentService rag, GeminiClientService gemini, PlaywrightRunnerService playwright, EmailService mail,
    TicketJobQueue queue, ReporterTokenService reporterTokens, IWebHostEnvironment env, ILogger<TicketWorkflowService> log)
{
    /// Runs Playwright with the reporter's own session when available, otherwise with the project test login.
    private async Task<VerificationRun> RunAsAsync(SupportTicket t, Project p, List<ReproStep> steps, string runType)
    {
        var (session, note) = reporterTokens.BuildSession(t, p);
        var run = await playwright.RunAsync(t, p, steps, runType, session);
        if (note != null) run.Summary = (run.Summary ?? "") + "\n· " + note;
        if (HostMismatch(t, p) is { } mismatch) run.Summary = (run.Summary ?? "") + "\n· " + mismatch;
        return run;
    }

    /// The report came from a different host/port than the project's Base URL (e.g. HRMS moved from :4300 to :4200).
    private static string? HostMismatch(SupportTicket t, Project p)
    {
        if (!Uri.TryCreate(t.PageUrl, UriKind.Absolute, out var page) || !Uri.TryCreate(p.BaseUrl, UriKind.Absolute, out var baseUri)) return null;
        return page.Authority.Equals(baseUri.Authority, StringComparison.OrdinalIgnoreCase) ? null
            : $"The report came from {page.Scheme}://{page.Authority}, but Project Master has {p.ProjectCode} at {baseUri.Scheme}://{baseUri.Authority}. Update the Base URL if the HRMS moved.";
    }

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
    private static string Short(string? s, int n = 60) { s = (s ?? "").ReplaceLineEndings(" ").Trim(); return s.Length <= n ? s : s[..n] + "…"; }
    private static string Pre(string? s) => string.IsNullOrWhiteSpace(s) ? "" :
        $"<pre style=\"background:#F1F5F9;color:#334155;padding:12px;border-radius:8px;white-space:pre-wrap;font:12px/1.5 'JetBrains Mono',Consolas,monospace;margin:10px 0 0\">{E(s)}</pre>";

    private string? AbsPath(string? webPath) => string.IsNullOrEmpty(webPath) ? null
        : Path.Combine(env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"), webPath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));

    private async Task<(SupportTicket Ticket, Project Project, Team? Team)> LoadAsync(string code)
    {
        var t = await tickets.GetAsync(code) ?? throw new InvalidOperationException($"Ticket {code} not found");
        var p = await projects.GetAsync(t.ProjectId) ?? throw new InvalidOperationException($"Project {t.ProjectId} not found");
        return (t, p, await teams.GetAsync(p.TeamId));
    }

    /// All team members; falls back to the Team Lead so a team without members still gets bug emails.
    private List<string> Developers(Team? team)
    {
        var emails = team?.Members.Select(m => m.Email).Where(e => !string.IsNullOrWhiteSpace(e)).ToList() ?? new();
        if (emails.Count > 0) return emails;
        if (!string.IsNullOrWhiteSpace(team?.LeadEmail))
        {
            log.LogWarning("{Team} has no members; sending developer email to the Team Lead {Lead}", team!.TeamName, team.LeadEmail);
            return [team.LeadEmail];
        }
        log.LogWarning("Project has no team assigned; developer email has no recipients");
        return emails;
    }

    // ===================== Initial triage (also used by "Re-run verification") =====================
    /// When rerun=true the whole triage runs again with the current prompt/guards; emails are only re-sent when
    /// the outcome changes, so developers are not spammed with an identical "bug reproduced" mail.
    public async Task InitialTriageAsync(string code, CancellationToken ct, bool rerun = false)
    {
        var (t, p, team) = await LoadAsync(code);
        var previous = rerun ? t.Status : null;
        if (rerun) log.LogInformation("{Code}: re-running verification (was {Status})", code, previous);
        bool Unchanged(string next) => rerun && previous == next;
        t.Status = TicketStatus.Analyzing;
        await tickets.UpdateAsync(t);

        // The module the report is ABOUT wins over the page it was sent from: "unable to raise territory requisition" reported
        // from the Dashboard is a Territory Requisition issue, so triage reads that module's BRD and reproduces on its screen
        // (spec targeted-reproduction.md AC-1). The ticket keeps the reporting route and page URL.
        var all = await modules.GetByProjectAsync(p.ProjectId);
        var pageModule = await modules.MatchAsync(p.ProjectId, t.RoutePath ?? t.PageUrl, t.ModuleName);
        var named = ModuleNameMatcher.NamedIn(t.Description, all);
        var module = named is not null && named.ModuleId != pageModule?.ModuleId ? named
            : pageModule ?? (t.ModuleId is int mid ? await modules.GetAsync(mid) : null);
        if (module != null) { t.ModuleId = module.ModuleId; t.ModuleName = module.ModuleName; }
        t.TargetRoute = module is not null && module.ModuleId != pageModule?.ModuleId ? ConcreteRoute(module.RoutePattern) : null;
        t.ModulesOverview = string.Join("\n", all.Select(m => $"- {m.ModuleName}: {ConcreteRoute(m.RoutePattern)}"));
        if (t.TargetRoute != null)
            log.LogInformation("{Code}: the report names {Module}; reproducing on {Route} instead of the reporting page {Page}", code, module!.ModuleName, t.TargetRoute, t.RoutePath);
        var brd = module != null ? await rag.RetrieveAsync(module.ModuleId, $"{t.ModuleName}\n{t.Description}", 5, ct) : new List<string>();

        var triage = await gemini.TriageAsync(t, brd, AbsPath(t.UserScreenshotPath), ct);
        t.TriageType = triage.TriageType;
        t.ActionType = triage.ActionType;
        t.ViolatedBrdRule = triage.ViolatedBrdRule;
        t.UserExplanation = triage.UserExplanation;
        t.ReproPlanJson = JsonSerializer.Serialize(triage.ReproSteps, JsonDefaults.Web);
        log.LogInformation("{Code}: module={Module} brdChunks={N} -> {Triage}/{Action}", code, t.ModuleName ?? "(unmatched)", brd.Count, t.TriageType, t.ActionType);

        switch (triage.TriageType)
        {
            case TriageTypes.ExpectedBehavior:
                t.Status = TicketStatus.ExpectedBehaviorClosed;
                if (Unchanged(t.Status)) break;
                t.EmailMessageId = await mail.SendAsync([t.ReporterEmail], $"Your issue on {t.ModuleName} — working as designed", t,
                    new EmailContent("Working as designed",
                        $"Thanks for reporting this. We checked the approved requirements for <b>{E(t.ModuleName)}</b>.<br><br>{E(t.UserExplanation)}"));
                break;

            case TriageTypes.ChangeRequest:
                t.Status = TicketStatus.ChangeRequestRouted;
                if (Unchanged(t.Status)) break;
                t.EmailMessageId = await mail.SendAsync([team?.LeadEmail], $"Change request for {t.ModuleName}: {Short(t.Description)}", t,
                    new EmailContent("Change request — needs your decision",
                        $"Hi {E(team?.LeadName)}, a user asked for something that is <b>not covered by the current BRD/PRD</b>. Please review and prioritise.<br><br><i>{E(t.UserExplanation)}</i>",
                        ScreenshotPath: t.UserScreenshotPath));
                break;

            case TriageTypes.SupportTool:
                await HandleSupportToolAsync(t, p, team, previous);
                break;

            default:
                if (triage.ActionType == TriageTypes.WriteDestructive) await HandleWriteBugAsync(t, team, previous, p, triage.ReproSteps);
                else await HandleReadBugAsync(t, p, team, triage.ReproSteps, previous,
                    screenshotUnread: triage.Offline && !string.IsNullOrEmpty(t.UserScreenshotPath) && SupportToolSignals.IsVague(t.Description));
                break;
        }
        await tickets.UpdateAsync(t);
    }

    /// A module's route pattern as a URL the agent can open: wildcard/parameter segments are dropped ("/a/:id/b" → "/a").
    private static string ConcreteRoute(string pattern)
    {
        var parts = ("/" + (pattern ?? "").Trim('/')).Split('/', StringSplitOptions.RemoveEmptyEntries);
        var keep = parts.TakeWhile(s => !s.Contains('*') && !s.StartsWith(':')).ToList();
        return "/" + string.Join('/', keep);
    }

    /// Read-only health check of the reported page: open it and make sure no error message shows. Failing or empty API
    /// calls are detected by the runner. Never saves or submits anything.
    private static List<ReproStep> PageHealthCheck(SupportTicket t) =>
    [
        new("goto", Url: t.TargetRoute ?? t.RoutePath ?? "/"),
        new("assertNotVisible", Selector: "text=/oops|something went wrong|error occurred/i")
    ];

    /// The report is about TARS's own support window (stuck "Submitting…", help chat not answering). The window problem
    /// is recorded, and the reported HRMS page is still checked read-only, because a real HRMS fault may be behind the report:
    /// a failed check makes it a normal read-only bug for the developers; otherwise it stays a support-tool issue
    /// (spec support-tool-issues AC-1a–d).
    private async Task HandleSupportToolAsync(SupportTicket t, Project p, Team? team, string? previous)
    {
        var restart = SupportToolSignals.RestartNote(t.CreatedAt);
        var page = t.ModuleName ?? "the HRMS page";
        await tickets.AddRunAsync(new VerificationRun
        {
            TicketId = t.TicketId, RunType = "SupportCheck", Passed = false, ExecutedAt = DateTime.UtcNow,
            Summary = "The report is about the support window itself (Report a bug / help chat). " +
                      $"The {t.ModuleName ?? "HRMS"} page is also checked read-only (see the reproduction / re-verification run); developers are emailed only if that check finds a real fault." +
                      (restart != null ? "\n· " + restart + " Requests sent while it was restarting got no answer." : "")
        });

        var steps = PageHealthCheck(t);
        t.ReproPlanJson = JsonSerializer.Serialize(steps, JsonDefaults.Web);
        t.Status = TicketStatus.Reproducing;
        await tickets.UpdateAsync(t);
        var run = await RunAsAsync(t, p, steps, previous != null ? "Rerun" : "Initial");
        if (run.Inconclusive)
            run.Summary += "\n· The page could not be checked, so the ticket stays a support-tool issue and no developer was emailed. Use Re-run verification once the HRMS is reachable.";
        await tickets.AddRunAsync(run);
        t.CapturedCurl = run.ApiCurl;
        t.ResponsePreview = run.ResponsePreview;

        var windowNote = restart != null
            ? $"The support service was restarting at {SupportToolSignals.StartedAtUtc:HH:mm} UTC, just before your report, so your request could not get through. "
            : "";

        if (!run.Passed && !run.Inconclusive)
        {
            // A real HRMS fault behind the support-window report: from here it is a normal read-only bug.
            t.TriageType = TriageTypes.Bug;
            t.ActionType = TriageTypes.ReadOnly;
            t.Status = TicketStatus.AwaitingFix;
            t.UserExplanation =
                $"Thanks for reporting this. The support window itself had a problem. {windowNote}" +
                $"We also checked {page} and found a real problem there, so we sent the details to the development team.";
            log.LogInformation("{Code}: support-tool report, but the page check failed — routed to developers as a read-only bug", t.TicketCode);
            if (previous == TicketStatus.AwaitingFix) return;   // still reproduced — developers already have the evidence
            t.EmailMessageId = await mail.SendAsync(Developers(team), $"Bug reproduced in {t.ModuleName}: {Short(t.Description)}", t,
                new EmailContent("Bug reproduced by the QA agent",
                    "The reporter's support window got stuck, so their report was short. The QA agent then checked the reported page in a " +
                    "headless browser (read-only) and found a real problem. Reply to this email with your fix status " +
                    "(e.g. <i>“Fixed and deployed to UAT”</i>) and the agent will re-test it automatically." + Pre(run.Summary),
                    run.ApiCurl, run.ScreenshotPath, run.ResponsePreview));
            await NotifyReporterAssignedAsync(t, team, "Your support window had a problem, but we also checked the page and found a real issue. " +
                "We sent the evidence to the development team and will re-test it as soon as they report a fix.", run.ScreenshotPath);
            return;
        }

        t.Status = TicketStatus.SupportToolIssue;
        t.UserExplanation =
            $"Thanks for reporting this. It looks like the support window itself had a problem. {windowNote}" +
            (run.Passed ? $"We also checked {page} and it works normally. " : "") +
            "The support window is working again now, so please try once more. If it gets stuck again, tell your support contact.";
        log.LogInformation("{Code}: support-tool issue; page check {Result}{Restart}", t.TicketCode,
            run.Passed ? "passed" : "inconclusive", restart != null ? " (" + restart + ")" : "");
        if (previous == TicketStatus.SupportToolIssue) return;

        // Developers were told it was a bug earlier — tell them it no longer reproduces.
        if (run.Passed && previous is TicketStatus.AwaitingFix or TicketStatus.Escalated or TicketStatus.NeedsMoreInfo)
            await mail.SendAsync(Developers(team), $"Closed after re-verification — no issue found in {t.ModuleName}", t,
                new EmailContent("Re-verification passed — no action needed",
                    "The QA agent re-ran this ticket and the page now works as expected. The report was about the support window, so it was " +
                    "closed as a <b>support tool issue</b>. You can ignore the earlier bug email for this ticket." + Pre(run.Summary),
                    ScreenshotPath: run.ScreenshotPath));
        await NotifyReporterAsync(t, $"About your report — the support window", "The problem was with the support window", t.UserExplanation);
    }

    private async Task NotifyReporterAsync(SupportTicket t, string subject, string headline, string? text)
    {
        if (string.IsNullOrWhiteSpace(t.ReporterEmail) || !t.ReporterEmail.Contains('@')) return;
        try { t.EmailMessageId = await mail.SendAsync([t.ReporterEmail], subject, t, new EmailContent(headline, E(text))); }
        catch (Exception ex) { log.LogWarning("Reporter email for {Code} failed: {Msg}", t.TicketCode, ex.Message); }
    }

    private async Task HandleReadBugAsync(SupportTicket t, Project p, Team? team, List<ReproStep> steps, string? previous = null, bool screenshotUnread = false)
    {
        var rerun = previous != null;
        t.Status = TicketStatus.Reproducing;
        await tickets.UpdateAsync(t);
        var run = await RunAsAsync(t, p, steps, rerun ? "Rerun" : "Initial");
        if (screenshotUnread && run.Passed && !run.Inconclusive)
            run.Summary += "\n· Not closed: the report is vague and its screenshot could not be read automatically (offline triage), so a person needs to look at it.";
        await tickets.AddRunAsync(run);
        t.CapturedCurl = run.ApiCurl;
        t.ResponsePreview = run.ResponsePreview;

        if (run.Inconclusive)
        {
            // Configuration problem on our side (HRMS down, no session, wrong test login) — don't blame the code or the reporter.
            t.Status = TicketStatus.Error;
            log.LogWarning("{Code}: verification inconclusive — {Summary}", t.TicketCode, run.Summary);
            return;
        }

        if (!run.Passed)
        {
            t.Status = TicketStatus.AwaitingFix;
            if (previous == TicketStatus.AwaitingFix) return;   // still reproduced — developers already have the evidence
            t.EmailMessageId = await mail.SendAsync(Developers(team), $"Bug reproduced in {t.ModuleName}: {Short(t.Description)}", t,
                new EmailContent("Bug reproduced by the QA agent",
                    "The QA agent reproduced this issue automatically in a headless browser. Reply to this email with your fix status " +
                    "(e.g. <i>“Fixed and deployed to UAT”</i>) and the agent will re-test it automatically." + Pre(run.Summary),
                    run.ApiCurl, run.ScreenshotPath, run.ResponsePreview));
            await NotifyReporterAssignedAsync(t, team, "We reproduced the issue automatically and sent the evidence to the development team. " +
                "We'll re-test it as soon as they report a fix and email you the result.", run.ScreenshotPath);
        }
        else if (screenshotUnread)
        {
            // The page works, but the only real evidence (the screenshot) was not read: don't tell the reporter "no issue".
            t.Status = TicketStatus.NeedsMoreInfo;
            t.UserExplanation =
                $"We checked {t.ModuleName ?? "the page"} and it loaded correctly, but your description does not say what went wrong and we could not " +
                "read your screenshot automatically. A support person will look at your screenshot and get back to you.";
            if (previous == TicketStatus.NeedsMoreInfo) return;
            await NotifyReporterAsync(t, $"We're looking at your screenshot — {t.ModuleName}", "A person will look at your screenshot", t.UserExplanation);
        }
        else
        {
            // The agent opened the same page (as the reporter when their session was shared) and everything worked.
            var asReporter = run.Summary?.Contains("Reproduced as the reporter", StringComparison.Ordinal) == true;
            var transient = ReporterSawNetworkFailure(t);
            t.Status = TicketStatus.NoIssueFound;
            t.UserExplanation =
                $"We checked {t.ModuleName ?? "the page"} on {DateTime.UtcNow:dd MMM yyyy HH:mm} UTC{(asReporter ? " signed in with your own session" : "")} " +
                "and it loaded correctly: all data requests succeeded and returned records. " +
                (transient
                    ? "Your browser had recorded requests that got no response from the server, which usually means a temporary network or server interruption at that moment. "
                    : "") +
                "No issue was found, so this ticket has been closed. " +
                "If it happens again, please use Report Issue right away and mention the exact steps and filters you used.";
            if (previous == TicketStatus.NoIssueFound) return;
            t.EmailMessageId = await mail.SendAsync([t.ReporterEmail], $"No issue found — {t.ModuleName}", t,
                new EmailContent("We checked — no issue found",
                    $"Thanks for reporting this. {E(t.UserExplanation)}<br><br>The screenshot below shows the page as our agent saw it.",
                    ScreenshotPath: run.ScreenshotPath));

            // Developers were told it was a bug earlier — tell them it no longer reproduces.
            if (previous is TicketStatus.AwaitingFix or TicketStatus.Escalated or TicketStatus.NeedsMoreInfo)
                await mail.SendAsync(Developers(team), $"Closed after re-verification — no issue found in {t.ModuleName}", t,
                    new EmailContent("Re-verification passed — no action needed",
                        "The QA agent re-ran this ticket and the page now works as expected, so it was closed as <b>No issue found</b>. " +
                        "You can ignore the earlier bug email for this ticket." + Pre(run.Summary),
                        ScreenshotPath: run.ScreenshotPath));
        }
    }

    private async Task HandleWriteBugAsync(SupportTicket t, Team? team, string? previous = null, Project? p = null, List<ReproStep>? preWrite = null)
    {
        // "Unable to raise X": check everything up to the write, read-only, on the target screen (open it, open the form, its
        // dropdowns load, no error). Never the final Save — golden rule 6 (spec targeted-reproduction.md AC-3).
        // Runs before any update of the ticket: saving a WriteDestructive ticket purges the reporter session this replay may use.
        VerificationRun? pre = null;
        if (p is not null && preWrite is { Count: > 0 })
        {
            pre = await RunAsAsync(t, p, preWrite, previous != null ? "Rerun" : "Initial");
            pre.Summary = "Read-only check up to the write (the final Save/Submit is never replayed on the live HRMS).\n" + pre.Summary;
            await tickets.AddRunAsync(pre);
            if (!pre.Passed && !pre.Inconclusive)
            {
                // The flow breaks before anything is written (screen, form or dropdowns): a reproduced read-only bug with evidence.
                t.ActionType = TriageTypes.ReadOnly;
                t.CapturedCurl = pre.ApiCurl;
                t.ResponsePreview = pre.ResponsePreview;
                t.Status = TicketStatus.AwaitingFix;
                log.LogInformation("{Code}: pre-write check failed — reproduced as a read-only bug", t.TicketCode);
                if (previous == TicketStatus.AwaitingFix) return;
                t.EmailMessageId = await mail.SendAsync(Developers(team), $"Bug reproduced in {t.ModuleName}: {Short(t.Description)}", t,
                    new EmailContent("Bug reproduced by the QA agent",
                        "The QA agent walked the flow in a headless browser up to the point where data would be saved (it never saves on the live " +
                        "HRMS) and it already fails there. Each step and its screenshot are on the ticket page. Reply with your fix status and the " +
                        "agent will re-test it automatically." + Pre(pre.Summary), pre.ApiCurl, pre.ScreenshotPath, pre.ResponsePreview));
                await NotifyReporterAssignedAsync(t, team, "We reproduced the problem automatically and sent the evidence to the development team. " +
                    "We'll re-test it as soon as they report a fix.", pre.ScreenshotPath);
                return;
            }
        }

        var calls = new List<RecentApiCallDto>();
        try { if (!string.IsNullOrEmpty(t.RecentApiCallsJson)) calls = JsonSerializer.Deserialize<List<RecentApiCallDto>>(t.RecentApiCallsJson, JsonDefaults.Web) ?? new(); }
        catch { }
        // The write the reporter actually attempted (journey / write-named endpoint) beats "the last failing call",
        // which is often just the list refresh that failed with it (spec user-journey AC-6).
        var failed = JourneyAnalyzer.FindFailedWrite(t);
        var pick = (failed is null ? null : calls.LastOrDefault(c => c.Url == failed.Call.Url && c.Status == failed.Call.Status && c.Timestamp == failed.Call.Timestamp) ?? failed.Call)
                   ?? calls.LastOrDefault(c => !c.Ok) ?? (t.TargetRoute is null ? calls.LastOrDefault() : null);   // calls from another page say nothing about the target screen
        if (t.TargetRoute is not null && pick is { Ok: true }) pick = null;   // a successful call from the reporting page is no evidence for the target screen
        var preview = pick == null ? null : $"HTTP {pick.Status} {pick.Url}\n{pick.ResponsePreview}";
        var context = failed is null ? "" :
            $"{(failed.Control is null ? "" : $" The reporter clicked \"{failed.Control}\" just before this call.")}" +
            $"{(failed.SimultaneousFailures > 0 ? $" {failed.SimultaneousFailures} other call(s) also got no response within 2 s, so the HRMS API was probably unreachable (network, CORS or server down) rather than this endpoint rejecting the data." : "")}";
        t.CapturedCurl = pick?.Curl;
        t.ResponsePreview = preview;

        await tickets.AddRunAsync(new VerificationRun
        {
            TicketId = t.TicketId, RunType = "HrmsCapture", Passed = false, ApiCurl = pick?.Curl, ResponsePreview = preview,
            ScreenshotPath = t.UserScreenshotPath,
            Summary = (pre is { Passed: true } ? "Read-only check up to the save passed (see that run's steps). "
                       : pre is { Inconclusive: true } ? "Read-only check up to the save could not run (see that run). " : "") +
                (pick == null
                ? "Final save not replayed (write/destructive action). The HRMS attached no failing API call for this screen."
                : $"Live replay skipped (write/destructive action) to protect data. Using the HRMS-captured call: {pick.Method} {pick.Url} -> HTTP {pick.Status}.{context}")
        });

        t.Status = TicketStatus.AwaitingFix;
        if (previous == TicketStatus.AwaitingFix) return;   // re-run with the same outcome — no duplicate emails
        t.EmailMessageId = await mail.SendAsync(Developers(team), $"Bug (write action) in {t.ModuleName}: {Short(t.Description)}", t,
            new EmailContent("Bug needs a developer fix",
                "This flow changes data, so the agent did <b>not</b> replay the final save on the live application. " +
                (pre is { Passed: true } ? "It did walk the flow read-only up to that point (screen, form, dropdowns) and everything there worked — see each step and its screenshot on the ticket page. "
                 : pre is { Inconclusive: true } ? "Its read-only check up to the save could not run (see the ticket page). " : "") +
                (pick is null ? "The HRMS did not attach a failing call." : "Below is the exact failing call captured from the user's HRMS session.") + E(context) + " " +
                "After fixing it, open the developer verification page, confirm the fix and add a one-line note — the reporter will then be asked to confirm.",
                pick?.Curl, pre?.ScreenshotPath ?? t.UserScreenshotPath, preview, DevVerifyButton: true));
        await NotifyReporterAssignedAsync(t, team, "The development team has been notified with the exact failing request from your session. " +
            "Once they confirm a fix, you'll get an email asking you to check it with one click.", null);
    }

    /// Acknowledges the reporter when a bug is assigned. Its Message-ID is not stored, so threading
    /// for developer replies stays on the developer email.
    private async Task NotifyReporterAssignedAsync(SupportTicket t, Team? team, string introText, string? screenshot)
    {
        if (string.IsNullOrWhiteSpace(t.ReporterEmail) || !t.ReporterEmail.Contains('@')) return;
        try
        {
            await mail.SendAsync([t.ReporterEmail], $"We're on it — {t.ModuleName}", t,
                new EmailContent("Your issue was confirmed and assigned",
                    $"{E(introText)}<br><br>Assigned to <b>{E(team?.TeamName ?? "the development team")}</b>. You don't need to reply to this email.",
                    ScreenshotPath: screenshot));
        }
        catch (Exception ex) { log.LogWarning("Reporter acknowledgement for {Code} failed: {Msg}", t.TicketCode, ex.Message); }
    }

    /// True when the reporter's own browser captured calls with no response (status 0) or a 5xx error.
    private static bool ReporterSawNetworkFailure(SupportTicket t)
    {
        try
        {
            return !string.IsNullOrEmpty(t.RecentApiCallsJson) &&
                   (JsonSerializer.Deserialize<List<RecentApiCallDto>>(t.RecentApiCallsJson, JsonDefaults.Web) ?? new())
                   .Any(c => c.Status is null or 0 or >= 500);
        }
        catch { return false; }
    }

    /// Only the ticket's team (members or lead) may drive the fix workflow by email.
    public async Task<bool> IsTeamSenderAsync(string code, string sender)
    {
        var (_, _, team) = await LoadAsync(code);
        if (team is null) return false;
        return team.LeadEmail.Equals(sender, StringComparison.OrdinalIgnoreCase)
            || team.Members.Any(m => m.Email.Equals(sender, StringComparison.OrdinalIgnoreCase));
    }

    // ===================== Retest after developer says Fixed =====================
    public async Task RetestAsync(string code, CancellationToken ct)
    {
        var (t, p, team) = await LoadAsync(code);
        if (t.ActionType == TriageTypes.WriteDestructive)
        {
            // A "Fixed" email reply is the developer step of the write track (spec write-bug-confirmation-order AC-6).
            await AddConfirmRunAsync(t, "DevConfirm", true, $"Developer confirmed a fix by email reply — {t.DevFixNote}");
            await RequestUserConfirmAsync(t, "The development team reports this issue is fixed. Please try the action again in HRMS and confirm with one click.");
            return;
        }

        t.Status = TicketStatus.Retesting;
        await tickets.UpdateAsync(t);
        var steps = new List<ReproStep>();
        try { if (!string.IsNullOrEmpty(t.ReproPlanJson)) steps = JsonSerializer.Deserialize<List<ReproStep>>(t.ReproPlanJson, JsonDefaults.Web) ?? new(); }
        catch { }

        var run = await RunAsAsync(t, p, steps, "Retest");
        await tickets.AddRunAsync(run);
        if (run.Inconclusive)
        {
            t.Status = TicketStatus.Error;
            log.LogWarning("{Code}: retest inconclusive — {Summary}", t.TicketCode, run.Summary);
            await tickets.UpdateAsync(t);
            return;
        }
        if (run.Passed)
        {
            t.Status = TicketStatus.Closed;
            t.EmailMessageId = await mail.SendAsync([t.ReporterEmail], $"Fixed & verified — {t.ModuleName}", t,
                new EmailContent("Your issue is fixed and verified",
                    "Good news — the developer fixed this issue and our QA agent re-tested it automatically. It now passes." + Pre(run.Summary),
                    ScreenshotPath: run.ScreenshotPath));
        }
        else
        {
            t.Status = TicketStatus.Escalated;
            t.CapturedCurl = run.ApiCurl ?? t.CapturedCurl;
            t.ResponsePreview = run.ResponsePreview ?? t.ResponsePreview;
            t.EmailMessageId = await mail.SendAsync([team?.LeadEmail], $"ESCALATION: fix not verified — {t.ModuleName}", t,
                new EmailContent("Escalation — re-test failed after a reported fix",
                    $"Hi {E(team?.LeadName)}, a developer reported this ticket as fixed, but the automated re-test still fails. Fresh evidence below." + Pre(run.Summary),
                    run.ApiCurl, run.ScreenshotPath, run.ResponsePreview));
        }
        await tickets.UpdateAsync(t);
    }

    // ===================== Developer reply (IMAP or simulated) =====================
    public async Task<string> HandleDevReplyAsync(string code, string sender, string text, CancellationToken ct = default)
    {
        var (t, _, team) = await LoadAsync(code);
        var classification = await gemini.ClassifyReplyAsync(text, ct);
        t.DevFixNote = $"{sender}: {Short(text, 1000)}";
        log.LogInformation("{Code}: developer reply from {Sender} classified as {Class}", code, sender, classification);

        switch (classification)
        {
            case "Fixed" when t.ActionType == TriageTypes.WriteDestructive && !CanDevConfirm(t):
                // Strict order on the write track: a fix only counts while the ticket is waiting for one.
                log.LogInformation("{Code}: ignored \"Fixed\" reply from {Sender} — ticket is {Status}, not waiting for a fix", code, sender, t.Status);
                break;
            case "Fixed":
                t.Status = TicketStatus.RetestQueued;
                await tickets.UpdateAsync(t);
                await queue.EnqueueAsync(new TicketJob(code, JobTypes.Retest));
                break;
            case "WontFix":
                t.Status = TicketStatus.WontFix;
                t.EmailMessageId = await mail.SendAsync([t.ReporterEmail, team?.LeadEmail], $"Update on your issue — {t.ModuleName}", t,
                    new EmailContent("Marked as won't fix", "The development team responded:" + Pre(text)));
                await tickets.UpdateAsync(t);
                break;
            default:
                t.Status = TicketStatus.NeedsMoreInfo;
                t.EmailMessageId = await mail.SendAsync([t.ReporterEmail], $"The developer needs more information — {t.ModuleName}", t,
                    new EmailContent("More information needed", "Please reply to this email with the details requested:" + Pre(text)));
                await tickets.UpdateAsync(t);
                break;
        }
        return classification;
    }

    // ===================== Write track: developer + reporter confirmation =====================
    // Strict order (spec write-bug-confirmation-order): AwaitingFix → Dev confirmed (PendingUserConfirm) → Reporter confirmed
    // (Closed | Escalated). Closed is reached only by a reporter answer, never automatically.

    /// States in which the developer may confirm a fix (Escalated = a new fix after the reporter said "still broken").
    public static readonly string[] DevConfirmableStatuses = [TicketStatus.AwaitingFix, TicketStatus.NeedsMoreInfo, TicketStatus.Escalated];

    public static bool CanDevConfirm(SupportTicket t) =>
        t.ActionType == TriageTypes.WriteDestructive && DevConfirmableStatuses.Contains(t.Status);

    public static bool HasReporterEmail(SupportTicket t) => !string.IsNullOrWhiteSpace(t.ReporterEmail) && t.ReporterEmail.Contains('@');

    private Task AddConfirmRunAsync(SupportTicket t, string runType, bool passed, string summary) =>
        tickets.AddRunAsync(new VerificationRun { TicketId = t.TicketId, RunType = runType, Passed = passed, Summary = summary, ExecutedAt = DateTime.UtcNow });

    public async Task DevConfirmAsync(SupportTicket t, string devEmail, string note)
    {
        t.DevFixNote = $"{devEmail}: {note}";
        await AddConfirmRunAsync(t, "DevConfirm", true, $"Developer {devEmail} confirmed a fix on the verification page: {note}");
        await RequestUserConfirmAsync(t,
            $"Developer <b>{E(devEmail)}</b> confirmed a fix: <i>{E(note)}</i><br>Please try again in HRMS and tell us with one click whether it works now.");
    }

    /// Statuses in which a developer may close a ticket as "not a code bug" (both tracks; spec dev-not-a-bug.md AC-2).
    public static bool CanDevCloseNotBug(SupportTicket t) => DevConfirmableStatuses.Contains(t.Status);

    /// The developer found no fault in the code (access, setup, master data, usage): close the ticket with their note and tell
    /// the reporter; no retest and no confirmation request (spec dev-not-a-bug.md AC-3).
    public async Task DevNotABugAsync(SupportTicket t, string devEmail, string note)
    {
        t.DevFixNote = $"{devEmail}: {note}";
        await AddConfirmRunAsync(t, "DevNotBug", true, $"Developer {devEmail} closed it as not a code bug: {note}");
        t.Status = TicketStatus.ExpectedBehaviorClosed;
        t.UserExplanation = $"A developer looked into your report: “{note}” This is not a fault in the application code, so the ticket has been closed. " +
                            "If you still need help, contact your HRMS administrator or report again with more details.";
        if (HasReporterEmail(t))
        {
            try
            {
                t.EmailMessageId = await mail.SendAsync([t.ReporterEmail], $"About your report — {t.ModuleName}", t,
                    new EmailContent("Checked by a developer — not a code problem",
                        $"Developer <b>{E(devEmail)}</b> looked into your report:<br><i>{E(note)}</i><br><br>This is not a fault in the application code, so the ticket has been closed."));
            }
            catch (Exception ex) { log.LogWarning("Reporter email for {Code} failed: {Msg}", t.TicketCode, ex.Message); }
        }
        await tickets.UpdateAsync(t);
    }

    private async Task RequestUserConfirmAsync(SupportTicket t, string introHtml)
    {
        t.Status = TicketStatus.PendingUserConfirm;
        if (HasReporterEmail(t))
            t.EmailMessageId = await mail.SendAsync([t.ReporterEmail], $"Please confirm the fix — {t.ModuleName}", t,
                new EmailContent("A fix is ready — please confirm", introHtml, ConfirmButtons: true));
        else
            // AC-5: no email to nobody. The ticket still waits for the reporter; the ticket page asks support to record their answer.
            log.LogWarning("{Code}: no reporter email — confirmation request not sent; waiting for support to record the reporter's answer", t.TicketCode);
        await tickets.UpdateAsync(t);
    }

    /// The reporter's answer, from the signed email link or recorded by support. Only valid in PendingUserConfirm (caller checks).
    /// <paramref name="via"/> describes how the answer arrived, e.g. "via the email link" or "recorded by X on behalf of the reporter".
    public async Task<string> UserConfirmAsync(SupportTicket t, bool fixedOutcome, string via, string? note = null)
    {
        var answer = fixedOutcome ? "Yes, it works" : "Still broken";
        await AddConfirmRunAsync(t, "ReporterConfirm", fixedOutcome,
            $"Reporter answered “{answer}” {via}.{(string.IsNullOrWhiteSpace(note) ? "" : $" Note: {note}")}");
        if (fixedOutcome)
        {
            t.Status = TicketStatus.Closed;
            await tickets.UpdateAsync(t);
            return t.Status;
        }
        var project = await projects.GetAsync(t.ProjectId);
        var team = await teams.GetAsync(project?.TeamId);
        t.Status = TicketStatus.Escalated;
        t.EmailMessageId = await mail.SendAsync([team?.LeadEmail], $"ESCALATION: reporter says still broken — {t.ModuleName}", t,
            new EmailContent("Escalation — reporter says the fix does not work",
                $"Hi {E(team?.LeadName)}, a developer confirmed a fix, but the reporter answered <b>Still broken</b> {E(via)}." +
                (string.IsNullOrWhiteSpace(note) ? "" : $"<br>Note: <i>{E(note)}</i>"),
                t.CapturedCurl, t.UserScreenshotPath, t.ResponsePreview));
        await tickets.UpdateAsync(t);
        return t.Status;
    }
}
