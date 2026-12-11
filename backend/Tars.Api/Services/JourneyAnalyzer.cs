using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tars.Api.Models;

namespace Tars.Api.Services;

/// Reads the reporter's recorded journey (spec user-journey-and-full-storage): turns it into read-only replay steps,
/// recognises a failed write (write control followed by a failing call) and formats it for the triage prompt.
/// Pure and static so it can be tested offline.
public static class JourneyAnalyzer
{
    /// Controls that change data. Clicking them is never replayed on the live HRMS (shared with the Playwright runner).
    public static readonly Regex WriteControlRx = new(
        @"\b(save|submit|delete|remove|approve|approved|reject|rejected|confirm|update|apply|send|upload|post|publish|cancel request|withdraw|sign)\b|type=['""]?submit",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// Endpoint names that write (last URL segment), e.g. ApproveRejectLeave, SaveEmployee, DeleteDepot.
    private static readonly Regex WriteEndpointRx = new(
        @"^(approve|reject|save|submit|delete|remove|update|insert|create|add|upload|cancel|withdraw|post|send|apply|assign|change|set|mark)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ReadEndpointRx = new(
        @"^(get|list|fetch|search|load|find|read|view|check|validate|download|export|count)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    /// The reporter talks about a data-changing action ("unable to approve", "can't save").
    private static readonly Regex WriteWordsRx = new(
        @"\b(approv\w*|reject\w*|sav(e|ed|ing)|submit\w*|delet\w*|remov\w*|updat\w*|upload\w*|cancel\w*|withdraw\w*|creat\w*|add(ed|ing)?|assign\w*)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public sealed record FailedWrite(string? Control, RecentApiCallDto Call, int SimultaneousFailures, bool FromJourney);

    public static List<JourneyEventDto> Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try { return JsonSerializer.Deserialize<List<JourneyEventDto>>(json, JsonDefaults.Web) ?? new(); }
        catch { return new(); }
    }

    private static List<RecentApiCallDto> Calls(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try { return JsonSerializer.Deserialize<List<RecentApiCallDto>>(json, JsonDefaults.Web) ?? new(); }
        catch { return new(); }
    }

    private static DateTimeOffset? Time(string? iso) =>
        DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : null;

    private static bool Failed(int? status) => status is 0 or >= 400;
    private static bool IsWriteControl(JourneyEventDto e) =>
        e.Type == "click" && (WriteControlRx.IsMatch(e.Label ?? "") || WriteControlRx.IsMatch(e.Selector ?? ""));

    private static string Endpoint(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        var path = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.AbsolutePath : url.Split('?')[0];
        return path.TrimEnd('/').Split('/').LastOrDefault() ?? "";
    }

    public static bool IsWriteEndpoint(RecentApiCallDto c)
    {
        if (string.Equals(c.Method, "GET", StringComparison.OrdinalIgnoreCase)) return false;
        var name = Endpoint(c.Url);
        return WriteEndpointRx.IsMatch(name) && !ReadEndpointRx.IsMatch(name);
    }

    /// AC-6: a write the reporter attempted that failed (status 0 or ≥ 400). With a journey: the last write-control click
    /// followed (≤ 20 s) by a failing non-GET call. Without one: the last failing write-named endpoint, but only when the
    /// description talks about a data-changing action.
    public static FailedWrite? FindFailedWrite(SupportTicket t)
    {
        var journey = Read(t.UserJourneyJson);
        var calls = Calls(t.RecentApiCallsJson);

        for (var i = journey.Count - 1; i >= 0; i--)
        {
            var click = journey[i];
            if (!IsWriteControl(click)) continue;
            var clickAt = Time(click.At);
            bool Soon(string? at) => clickAt is null || Time(at) is not { } x || (x >= clickAt.Value.AddSeconds(-1) && x <= clickAt.Value.AddSeconds(20));

            // Calls recorded in the journey itself (in order), else the captured calls by time.
            var fromJourney = journey.Skip(i + 1).TakeWhile(e => !IsWriteControl(e))
                .FirstOrDefault(e => e.Type == "api" && Failed(e.Status) && !string.Equals(e.Method, "GET", StringComparison.OrdinalIgnoreCase) && Soon(e.At));
            RecentApiCallDto? call = null;
            if (fromJourney != null)
                call = calls.LastOrDefault(c => Failed(c.Status) && SameUrl(c.Url, fromJourney.Url))
                       ?? new RecentApiCallDto { Url = fromJourney.Url, Method = fromJourney.Method, Status = fromJourney.Status, Timestamp = fromJourney.At };
            else if (clickAt != null)
                call = calls.FirstOrDefault(c => Failed(c.Status) && !string.Equals(c.Method, "GET", StringComparison.OrdinalIgnoreCase) && Soon(c.Timestamp) && Time(c.Timestamp) != null);
            if (call != null) return new FailedWrite(click.Label ?? click.Selector, call, Simultaneous(calls, call), true);
        }

        if (!WriteWordsRx.IsMatch(t.Description ?? "")) return null;
        var lastWrite = calls.LastOrDefault(c => Failed(c.Status) && IsWriteEndpoint(c));
        return lastWrite is null ? null : new FailedWrite(null, lastWrite, Simultaneous(calls, lastWrite), false);
    }

    private static bool SameUrl(string? a, string? b) =>
        !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && (a.Equals(b, StringComparison.OrdinalIgnoreCase) || Endpoint(a).Equals(Endpoint(b), StringComparison.OrdinalIgnoreCase));

    /// Other captured calls that also got no response within 2 s of the failed write: the API was probably unreachable.
    private static int Simultaneous(List<RecentApiCallDto> calls, RecentApiCallDto failed)
    {
        if (failed.Status != 0 || Time(failed.Timestamp) is not { } at) return 0;
        return calls.Count(c => !ReferenceEquals(c, failed) && c.Status == 0 && Time(c.Timestamp) is { } x && Math.Abs((x - at).TotalSeconds) <= 2);
    }

    /// AC-5: read-only replay of the reporter's path on the reported page — goto, then their clicks/selections in order,
    /// stopping before the first write control. Typed text is not known (masked), so only search/select values are filled.
    /// Dialogs the app opened by itself (no reporter action since arriving, a failing call just before, or an error-like
    /// title) and clicks inside them are skipped: they are the symptom, checked by the assertions, not steps to repeat.
    /// Empty when the journey has nothing usable.
    public static List<ReproStep> ReplaySteps(SupportTicket t, int max = 7)
    {
        var journey = Read(t.UserJourneyJson);
        if (journey.Count == 0) return new();
        var route = t.RoutePath ?? "/";
        var norm = (string? p) => Data.ModuleRepository.NormalizePath(p ?? "/");
        // Start from the last time the user arrived on the reported page.
        var start = journey.FindLastIndex(e => e.Type == "navigate" && norm(e.Route) == norm(route));
        var steps = new List<ReproStep> { new("goto", Url: route) };
        // Dialogs the app opened by itself (error popups, notices) are the symptom, not the reporter's path: requiring them
        // (and clicking "OK" inside them) would make a fixed page look like a broken plan.
        var symptomDialogs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var userActed = false;      // a click/select/input since arriving on the page
        var failedSince = false;    // a failing call since the reporter's last action
        foreach (var e in journey.Skip(start + 1))
        {
            if (steps.Count >= max) break;
            if (e.Type == "navigate" && norm(e.Route) != norm(route)) break;   // left the page: the rest is another screen
            if (IsWriteControl(e)) break;                                      // never replay a write
            if (e.Type == "api") { if (Failed(e.Status)) failedSince = true; continue; }
            if (e.Type == "dialog")
            {
                if (!userActed || failedSince || ErrorDialogRx.IsMatch(e.Label ?? ""))
                {
                    symptomDialogs.Add(e.Label ?? "");
                    continue;
                }
            }
            else if (!string.IsNullOrEmpty(e.Dialog) && symptomDialogs.Contains(e.Dialog)) continue;   // dismissing the symptom
            else if (e.Type is "click" or "select" or "input") { userActed = true; failedSince = false; }
            var selector = SelectorFor(e);
            switch (e.Type)
            {
                case "click" when selector != null:
                    steps.Add(new ReproStep("click", Selector: selector));
                    break;
                case "select" when selector != null && !string.IsNullOrWhiteSpace(e.Value):
                    steps.Add(string.Equals(e.Tag, "select", StringComparison.OrdinalIgnoreCase)
                        ? new ReproStep("selectOption", Selector: selector, Value: e.Value)
                        : new ReproStep("click", Selector: selector));
                    break;
                case "input" when selector != null && !string.IsNullOrWhiteSpace(e.Value) && !e.Value.StartsWith("[typed", StringComparison.Ordinal):
                    steps.Add(new ReproStep("fill", Selector: selector, Value: e.Value));
                    break;
                case "dialog" when !string.IsNullOrWhiteSpace(e.Label):
                    steps.Add(new ReproStep("assertVisible", Selector: ".p-dialog, .p-dynamic-dialog, .mat-mdc-dialog-container, [role=dialog]"));
                    break;
            }
        }
        // Collapse repeated identical steps (double clicks, re-opened menus).
        return steps.Where((s, i) => i == 0 || s != steps[i - 1]).ToList();
    }

    /// Dialog titles that announce a problem rather than a screen the reporter opened.
    private static readonly Regex ErrorDialogRx = new(
        @"\b(oops|error|failed|failure|went wrong|exception|unable|warning|alert)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RowPrefixRx =new(@"^tbody tr:nth-child\(\d+\)\s+", RegexOptions.Compiled);

    /// The recorded selector, plus a text-based alternative when the control has a short label (a Playwright CSS list:
    /// "button[aria-label='View leave'], button:has-text('View')"), so a changed attribute doesn't break the replay.
    /// Table-row scope is kept on both alternatives.
    private static string? SelectorFor(JourneyEventDto e)
    {
        var label = string.IsNullOrWhiteSpace(e.Label) || e.Label.Length > 60 || e.Label.Contains('\n') ? null : e.Label.Replace("'", "\\'");
        var tag = string.IsNullOrWhiteSpace(e.Tag) ? null : e.Tag.ToLowerInvariant();
        var byText = label is null || tag is "td" or "th" ? null : tag is null ? null : $"{tag}:has-text('{label}')";
        if (!string.IsNullOrWhiteSpace(e.Selector))
        {
            if (byText is null || e.Selector.Contains(":has-text(", StringComparison.Ordinal) || e.Selector.Contains(',')) return e.Selector;
            var row = RowPrefixRx.Match(e.Selector);
            return $"{e.Selector}, {(row.Success ? row.Value : "")}{byText}";
        }
        return byText ?? (label is null ? null : $"text='{label}'");
    }

    /// AC-5 (enforced): the reporter's own path is replayed first; the model only adds the checks for the symptom.
    /// Only the model's assertions are kept: every read-only click the journey recorded is already in the replay, so a model
    /// click is either a repeat (a second "View" would close the dialog or hit its overlay) or invented. Without a usable
    /// replay (only goto), the model's plan is returned unchanged.
    public static List<ReproStep> MergeWithReplay(List<ReproStep> replay, List<ReproStep> model, int max = 8)
    {
        if (replay.Count <= 1) return model;
        var checks = model.Where(s => s.Action.StartsWith("assert", StringComparison.OrdinalIgnoreCase) && !replay.Contains(s)).Take(3).ToList();
        if (checks.Count == 0) checks.Add(new ReproStep("assertNotVisible", Selector: "text=/oops|something went wrong|error occurred/i"));
        // Keep room for the checks: trim the replay's tail if needed, never its goto.
        return replay.Take(Math.Max(1, max - checks.Count)).Concat(checks).ToList();
    }

    /// Prompt lines, oldest first: "10:26:19 click "Approve" [button:has-text('Approve')] in "Leave Details" on /leave/...".
    public static string Describe(SupportTicket t, int max = 40)
    {
        var journey = Read(t.UserJourneyJson);
        if (journey.Count == 0) return "(not recorded)";
        return string.Join("\n", journey.TakeLast(max).Select(e =>
        {
            var at = Time(e.At) is { } x ? x.UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture) : "--:--:--";
            var what = e.Type switch
            {
                "api" => $"api {e.Method} {Endpoint(e.Url)} -> {(e.Status is { } s ? s.ToString(CultureInfo.InvariantCulture) : "?")}{(e.Status == 0 ? " (no response)" : "")}",
                "navigate" => $"navigate to {e.Route}",
                _ => $"{e.Type}{(string.IsNullOrWhiteSpace(e.Label) ? "" : $" \"{e.Label}\"")}{(string.IsNullOrWhiteSpace(e.Selector) ? "" : $" [{e.Selector}]")}" +
                     $"{(string.IsNullOrWhiteSpace(e.Value) ? "" : $" = {e.Value}")}"
            };
            var where = $"{(string.IsNullOrWhiteSpace(e.Dialog) ? "" : $" in dialog \"{e.Dialog}\"")}{(e.Type is "navigate" or "api" || string.IsNullOrWhiteSpace(e.Route) ? "" : $" on {e.Route}")}";
            return $"- {at} {what}{where}{(IsWriteControl(e) ? "   <-- WRITE control" : "")}";
        }));
    }
}
