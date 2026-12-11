using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;
using Tars.Api.Data;
using Tars.Api.Models;

namespace Tars.Api.Services;

/// Headless Chromium runner: optional auto-login with the project's test credentials, then
/// API/console capture, deterministic repro steps, cURL extraction and a screenshot.
public sealed class PlaywrightRunnerService(IOptions<AppOptions> app, IWebHostEnvironment env, ILogger<PlaywrightRunnerService> log) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IPlaywright? _pw;
    private IBrowser? _browser;
    private readonly bool _mask = app.Value.MaskAuthHeadersInCurl;

    private static readonly HashSet<string> SkipHeaders = ["host", "content-length", "connection", "accept-encoding", "user-agent"];
    private const string PasswordSel = "input[type='password']";
    private const string UsernameSel = "input[type='email'], input[name*='user' i], input[name*='email' i], " +
                                       "input[formcontrolname*='user' i], input[formcontrolname*='email' i], input[id*='user' i], input[type='text']";
    private const string SubmitSel = "button[type='submit'], input[type='submit'], button:has-text('Login'), button:has-text('Log in'), button:has-text('Sign In')";
    private const string LoginDoneJs =
        "startedOnLogin => { const p = document.querySelector(\"input[type='password']\"); " +
        "const gone = !p || !(p.offsetWidth || p.offsetHeight || p.getClientRects().length); " +
        "return gone || (startedOnLogin && !location.href.toLowerCase().includes('login')); }";
    /// Common error UI patterns (SweetAlert2 error, toastr/ngx-toastr error, Material snack bar error, "Oops"/"went wrong" text).
    private static readonly string[] ErrorUiSelectors =
    [
        ".swal2-popup.swal2-icon-error, .swal2-popup:has(.swal2-icon-error), .swal2-popup:has(.swal2-error)",
        ".toast-error, .ngx-toastr.toast-error, .p-toast-message-error, .mat-mdc-snack-bar-container.error, .snackbar-error",
        "text=/\\b(oops!?|something went wrong|internal server error|unable to (load|fetch))\\b/i"
    ];

    private static async Task<string> VisibleTextAsync(ILocator loc)
    {
        try
        {
            var text = System.Text.RegularExpressions.Regex.Replace((await loc.InnerTextAsync(new LocatorInnerTextOptions { Timeout = 1500 })) ?? "", @"\s+", " ").Trim();
            return text.Length == 0 ? "" : $": \"{(text.Length > 140 ? text[..140] + "…" : text)}\"";
        }
        catch { return ""; }
    }

    private enum DropdownKind { Populated, Empty, NotFound }
    private sealed record DropdownCheck(DropdownKind Kind, string Detail);

    /// "div:has-text('Select region')" / "text=Select region" → ("region", "Select region"): the plan found the dropdown by its placeholder.
    private static readonly Regex PlaceholderSelRx = new(@"(?:has-text\(\s*['""]|^text\s*=\s*['""]?)(?<ph>select\s+(?:an?\s+)?(?<field>[^'""\)]+?))['""]?\s*\)?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// Finds a form field by its label text (label + control in one wrapper, as in most form kits), marks its trigger with
    /// data-tars-dd and returns the text it shows ('' = placeholder or nothing). Read-only: only an attribute is added.
    private const string FieldByLabelJs = """
        ([field, placeholder]) => {
          const norm = s => (s || '').replace(/\*/g, '').replace(/\s+/g, ' ').trim().toLowerCase();
          const vis = e => !!(e.offsetWidth || e.offsetHeight || e.getClientRects().length);
          const f = norm(field), ph = norm(placeholder);
          document.querySelectorAll('[data-tars-dd]').forEach(e => e.removeAttribute('data-tars-dd'));
          const labels = [...document.querySelectorAll('label')].filter(l => vis(l))
            .filter(l => { const t = norm(l.textContent); return t === f || t === f + 's' || t + 's' === f; });
          for (const l of labels) {
            let box = l.parentElement;
            for (let i = 0; i < 3 && box; i++, box = box.parentElement) {
              const trigger = box.querySelector("select, [role=combobox], [aria-haspopup], .select-box, .dropdown-trigger, .p-dropdown, .p-select, .p-multiselect, mat-select, .ng-select");
              if (!trigger) continue;
              trigger.setAttribute('data-tars-dd', '1');
              const raw = (trigger.tagName === 'SELECT' ? (trigger.selectedOptions[0]?.textContent ?? '') : trigger.innerText).replace(/\s+/g, ' ').trim();
              const shown = norm(raw);
              return { found: true, value: !shown || shown === ph || shown === 'select' ? '' : raw };
            }
          }
          return { found: false, value: '' };
        }
        """;

    /// Visible options of an opened dropdown panel (any common kit), excluding the "Select" placeholder row.
    private const string CountOpenOptionsJs = """
        () => {
          const vis = e => !!(e.offsetWidth || e.offsetHeight || e.getClientRects().length);
          const rows = [...document.querySelectorAll("[role=option], .dropdown-option-row, .ms-item-row, .p-dropdown-item, .p-select-option, .p-multiselect-item, mat-option, .ng-option, .dropdown-item")]
            .filter(vis).filter(e => !/^\s*select\s*$/i.test(e.innerText || ''));
          const empty = [...document.querySelectorAll(".no-data, .p-dropdown-empty-message, .p-select-empty-message, .ng-option-disabled, .mat-mdc-option-disabled")]
            .some(e => vis(e) && /no (data|options?|results?|records?)|not found|empty/i.test(e.innerText || ''));
          return { count: rows.length, empty };
        }
        """;

    /// assertDropdownNotEmpty for native and custom dropdowns. A custom dropdown is populated when it already shows a selected value
    /// or when opening it lists options; it is empty when opening it lists none. Opening a dropdown is read-only.
    private static async Task<DropdownCheck> CheckDropdownAsync(IPage page, string selector)
    {
        ILocator? trigger = null;
        var name = selector;
        var ph = PlaceholderSelRx.Match(selector);
        if (ph.Success)
        {
            // Found by its placeholder: once a value is selected the placeholder is gone, so look the field up by its label.
            name = ph.Groups["field"].Value.Trim();
            // The form may still be rendering after the click that opened it: give the field up to 8 s to appear (same as a locator wait).
            System.Text.Json.JsonElement r = default;
            for (var deadline = DateTime.UtcNow.AddSeconds(8); ;)
            {
                r = await page.EvaluateAsync<System.Text.Json.JsonElement>(FieldByLabelJs, new[] { name, ph.Groups["ph"].Value.Trim() });
                if (r.GetProperty("found").GetBoolean() || DateTime.UtcNow >= deadline) break;
                await page.WaitForTimeoutAsync(400);
            }
            if (r.GetProperty("found").GetBoolean())
            {
                var value = r.GetProperty("value").GetString() ?? "";
                if (value.Length > 0) return new(DropdownKind.Populated, $"Dropdown '{name}' shows the selected value '{(value.Length > 60 ? value[..60] + "…" : value)}'.");
                trigger = page.Locator("[data-tars-dd='1']").First;
            }
        }

        if (trigger is null)
        {
            var loc = Loc(page, selector);
            // The label lookup above already waited 8 s; don't wait the full time twice.
            try { await loc.First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Attached, Timeout = ph.Success ? 2000 : 8000 }); }
            catch (TimeoutException) { return new(DropdownKind.NotFound, $"the dropdown was not found on the page (neither '{selector}' nor a field labelled '{name}')."); }
            // ":has-text" also matches every ancestor; the innermost match is the control itself.
            var idx = await loc.EvaluateAllAsync<int>("els => Math.max(0, els.findIndex(e => !els.some(o => o !== e && e.contains(o))))");
            trigger = loc.Nth(idx);
        }

        if (await trigger.EvaluateAsync<bool>("el => el.tagName === 'SELECT'"))
        {
            var n = await trigger.EvaluateAsync<int>("el => Array.from(el.options).filter(o => o.value !== '' && !o.disabled).length");
            return n > 0 ? new(DropdownKind.Populated, $"Dropdown '{name}' has {n} option(s).") : new(DropdownKind.Empty, $"Dropdown '{name}' has NO options");
        }

        try
        {
            await trigger.ClickAsync(new LocatorClickOptions { Timeout = 5000 });
            await page.WaitForTimeoutAsync(800);
            var o = await page.EvaluateAsync<System.Text.Json.JsonElement>(CountOpenOptionsJs);
            var count = o.GetProperty("count").GetInt32();
            return count > 0
                ? new(DropdownKind.Populated, $"Dropdown '{name}' lists {count} option(s) when opened.")
                : new(DropdownKind.Empty, $"Dropdown '{name}' has NO options when opened{(o.GetProperty("empty").GetBoolean() ? " (it says no data)" : "")}");
        }
        catch (TimeoutException) { return new(DropdownKind.NotFound, $"the dropdown '{name}' could not be opened."); }
        finally { try { await page.Keyboard.PressAsync("Escape"); } catch { } }
    }

    private string WebRoot => env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot");

    private async Task<IBrowser> GetBrowserAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_browser is { IsConnected: true }) return _browser;
            _pw ??= await Playwright.CreateAsync();
            _browser = await _pw.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
            return _browser;
        }
        finally { _gate.Release(); }
    }

    public async Task<VerificationRun> RunAsync(SupportTicket t, Project p, IReadOnlyList<ReproStep> plan, string runType, ReporterSession? session = null)
    {
        var run = new VerificationRun { TicketId = t.TicketId, RunType = runType, ExecutedAt = DateTime.UtcNow };
        var stepIssues = new List<string>();
        var notes = new List<string>();
        var stepLog = new List<RunStepDto>();
        var consoleErrors = new ConcurrentQueue<string>();
        var apiIssues = new ConcurrentQueue<(string Reason, string Curl, string Preview)>();
        var pending = new ConcurrentBag<Task>();
        string? lastCurl = null, lastPreview = null;

        var baseUrl = (p.BaseUrl ?? "").TrimEnd('/');
        string AbsUrl(string u) => u.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? u : baseUrl + "/" + u.TrimStart('/');
        var startUrl = !string.IsNullOrWhiteSpace(t.PageUrl) ? t.PageUrl! : AbsUrl(t.RoutePath ?? "/");

        var steps = plan.Where(s => !string.IsNullOrWhiteSpace(s.Action)).ToList();
        // An empty list is only evidence when missing data is what was reported (or the plan expects rows);
        // otherwise it is a normal state (e.g. a user with no dashboard items) and is recorded as a note.
        var dataExpected = ReportsMissingData(t.Description) || steps.Any(ExpectsData);
        var emptyLists = new ConcurrentQueue<string>();
        var aborted = new ConcurrentQueue<string>();
        var planBroken = false;
        if (steps.Count == 0 || !steps[0].Action.Equals("goto", StringComparison.OrdinalIgnoreCase)) steps.Insert(0, new ReproStep("goto"));
        var firstTarget = steps[0].Url ?? steps[0].Value;
        if (firstTarget is null) steps[0] = steps[0] with { Url = startUrl, Value = null };
        else if (ModuleRepository.NormalizePath(firstTarget) == ModuleRepository.NormalizePath(t.RoutePath ?? "/"))
        {
            // A plan of pure checks runs on the exact page the reporter was on. A plan that clicks its way somewhere (the journey
            // replay: list page → "Add cluster" → entry form) must start where it says, or its first click has nothing to press (SUP-1067).
            var interacts = steps.Skip(1).Any(s => s.Action.Trim().ToLowerInvariant() is "click" or "fill" or "select" or "selectoption");
            var reporterPage = Uri.TryCreate(startUrl, UriKind.Absolute, out var su) ? su : null;
            var samePage = reporterPage is null || ModuleRepository.NormalizePath(startUrl) == ModuleRepository.NormalizePath(firstTarget);
            var hash = startUrl.IndexOf("#/", StringComparison.Ordinal);
            var planStart = firstTarget.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? firstTarget
                : hash >= 0 ? startUrl[..hash] + "#/" + firstTarget.TrimStart('/')                       // hash-routed SPA
                : reporterPage is null ? startUrl : reporterPage.GetLeftPart(UriPartial.Authority) + "/" + firstTarget.TrimStart('/');
            steps[0] = steps[0] with { Url = !interacts || samePage ? startUrl : planStart, Value = null };
        }

        var authRel = p.EffectiveAuthStatePath;
        var authPath = Path.IsPathRooted(authRel) ? authRel : Path.Combine(env.ContentRootPath, authRel);

        IBrowserContext? ctx = null;
        try
        {
            var browser = await GetBrowserAsync();
            var opts = new BrowserNewContextOptions { IgnoreHTTPSErrors = true, ViewportSize = new ViewportSize { Width = 1440, Height = 900 } };
            // The reporter's session runs in a clean context: the shared project session is neither loaded nor overwritten.
            if (session is null && File.Exists(authPath)) opts.StorageStatePath = authPath;
            ctx = await browser.NewContextAsync(opts);
            if (session != null) await ApplyReporterSessionAsync(ctx, session);
            var page = await ctx.NewPageAsync();
            page.SetDefaultTimeout(8000);

            // 1) Pre-flight: open the reported page and authenticate if required. Nothing is recorded yet.
            string? blocker;
            try
            {
                await GotoAndSettleAsync(page, startUrl);
                if (session != null && !await IsLoginPageAsync(page, p))
                {
                    notes.Add($"Reproduced as the reporter using their HRMS session ({session.Storage}{(session.StorageKey is null ? "" : $" '{session.StorageKey}'")}, " +
                              $"{(string.IsNullOrEmpty(session.HeaderName) ? "token header sent by the app itself" : $"header '{session.HeaderName}'")}" +
                              $"{(session.ExpiresAt is { } exp ? $", valid until {exp:u}" : "")}).");
                    blocker = null;
                }
                else
                {
                    if (session != null) notes.Add("Reporter session was rejected by the HRMS (redirected to login); falling back to the project test login.");
                    blocker = await EnsureLoggedInAsync(page, ctx, p, authPath, authRel, notes, saveState: session is null);
                }
            }
            catch (Exception ex) { blocker = $"Could not open {startUrl}: {FirstLine(ex.Message)}"; }

            // Could not open the page or sign in: nothing was verified, so neither "reproduced" nor "no issue".
            if (blocker != null) { stepIssues.Add(blocker); run.Inconclusive = true; }
            else
            {
                // 2) Only after authentication: attach capture listeners, navigate cleanly and run the steps.
                page.Console += (_, m) => { if (m.Type == "error") consoleErrors.Enqueue(m.Text); };
                page.RequestFailed += (_, req) => { if (IsApi(req)) pending.Add(OnFailedAsync(req)); };
                page.Response += (_, res) => { if (IsApi(res.Request)) pending.Add(OnResponseAsync(res)); };

                async Task OnFailedAsync(IRequest req)
                {
                    // ERR_ABORTED = the browser cancelled the call (the page navigated or the app aborted it), not a server failure.
                    if (req.Failure?.Contains("ERR_ABORTED", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        aborted.Enqueue($"{req.Method} {req.Url} was cancelled by the browser (page navigated); not counted as a failure.");
                        return;
                    }
                    try { apiIssues.Enqueue(($"{req.Method} {req.Url} -> network failure ({req.Failure})", await BuildCurlAsync(req), "Network failure: " + req.Failure)); }
                    catch { }
                }

                async Task OnResponseAsync(IResponse res)
                {
                    try
                    {
                        var curl = await BuildCurlAsync(res.Request);
                        var body = "";
                        try { body = await res.TextAsync(); } catch { }
                        var preview = $"HTTP {res.Status} {res.Url}\n{(body.Length > 500 ? body[..500] : body)}";
                        lastCurl = curl;
                        lastPreview = preview;
                        if (!res.Ok)
                            apiIssues.Enqueue(($"{res.Request.Method} {res.Url} -> HTTP {res.Status}", curl, preview));
                        else if (res.Status == 200 && IsEmptyList(body))
                        {
                            if (dataExpected) apiIssues.Enqueue(($"{res.Request.Method} {res.Url} -> 200 OK but returned an EMPTY list", curl, preview));
                            else emptyLists.Enqueue($"{res.Request.Method} {res.Url} returned an empty list (not treated as a failure: the report is not about missing data).");
                        }
                    }
                    catch (Exception ex) { log.LogDebug("Response inspection failed: {Msg}", ex.Message); }
                }

                foreach (var s in steps)
                {
                    var action = s.Action.Trim().ToLowerInvariant();
                    var issuesBefore = stepIssues.Count;
                    var notesBefore = notes.Count;
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var stop = false;
                    try
                    {
                        switch (action)
                        {
                            case "goto":
                                await GotoAndSettleAsync(page, AbsUrl(s.Url ?? s.Value ?? t.RoutePath ?? "/"));
                                break;
                            case "click":
                                // Read-only only: never press a control that would write or delete data on the live HRMS.
                                if (WriteActionRx.IsMatch(s.Selector ?? ""))
                                {
                                    notes.Add($"Skipped click on '{s.Selector}': it looks like a write action (TARS never saves or deletes on the live HRMS).");
                                    break;
                                }
                                await Loc(page, s.Selector!).First.ClickAsync();
                                break;
                            case "fill":
                                await Loc(page, s.Selector!).First.FillAsync(s.Value ?? "");
                                break;
                            case "select":
                            case "selectoption":
                                await Loc(page, s.Selector!).First.SelectOptionAsync(s.Value ?? "");
                                break;
                            case "assertdropdownnotempty":
                                var sel = s.Selector ?? "select";
                                var dd = await CheckDropdownAsync(page, sel);
                                switch (dd.Kind)
                                {
                                    case DropdownKind.Populated: notes.Add(dd.Detail); break;
                                    case DropdownKind.Empty: stepIssues.Add($"{dd.Detail} (assertDropdownNotEmpty failed)."); break;
                                    default:
                                        // The control itself was not found: says nothing about the data, so never evidence of the bug.
                                        stepIssues.Add($"Step 'assertDropdownNotEmpty {sel}' could not run: {dd.Detail}");
                                        planBroken = true;
                                        break;
                                }
                                break;
                            case "assertvisible":
                                await Loc(page, s.Selector ?? "body").First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
                                break;
                            case "assertnotvisible":
                                // Give async errors (popups/toasts) a moment to appear, then require them to be absent.
                                var unwanted = s.Selector ?? "text=/oops|something went wrong/i";
                                await page.WaitForTimeoutAsync(2500);
                                if (await Loc(page, unwanted).First.IsVisibleAsync())
                                    stepIssues.Add($"Error shown on the page: '{unwanted}' is visible{await VisibleTextAsync(Loc(page, unwanted).First)}.");
                                else notes.Add($"'{unwanted}' did not appear.");
                                break;
                            default:
                                notes.Add($"Unknown step '{s.Action}' skipped.");
                                break;
                        }
                    }
                    catch (Exception ex) when (InvalidSelectorRx.IsMatch(ex.Message))
                    {
                        // The plan's selector is malformed: that says nothing about the HRMS, so it is never evidence of the bug.
                        stepIssues.Add($"Step '{s.Action} {s.Selector}' could not run: the selector is not valid ({FirstLine(ex.Message)})");
                        planBroken = true;
                    }
                    catch (Exception ex)
                    {
                        stepIssues.Add($"Step '{s.Action} {s.Selector ?? s.Url}' failed: {FirstLine(ex.Message)}");
                        if (action == "goto") stop = true;
                        // A control the plan needed (to open a dialog, pick a value…) was not found: the later checks no longer prove anything.
                        if (action is "click" or "fill" or "select" or "selectoption") planBroken = true;
                    }

                    // Every step leaves a record and its own screenshot, so anyone can see what the agent did (spec targeted-reproduction.md AC-4).
                    var blocked = notes.Skip(notesBefore).Any(n => n.StartsWith("Skipped click", StringComparison.Ordinal));
                    var failedStep = stepIssues.Count > issuesBefore;
                    var stepNote = failedStep ? stepIssues[^1] : notes.Count > notesBefore ? notes[^1] : null;
                    stepLog.Add(new RunStepDto(stepLog.Count + 1, action, StepTarget(s, action),
                        failedStep ? "failed" : blocked ? "blocked" : notes.Skip(notesBefore).Any(n => n.StartsWith("Unknown step", StringComparison.Ordinal)) ? "skipped" : "passed",
                        stepNote is null ? null : Trunc(stepNote, 400), (int)clock.ElapsedMilliseconds,
                        await StepScreenshotAsync(page, t.TicketCode, runType, stepLog.Count + 1)));
                    if (stop) break;
                }
                foreach (var rest in steps.Skip(stepLog.Count))
                    stepLog.Add(new RunStepDto(stepLog.Count + 1, rest.Action.Trim().ToLowerInvariant(), StepTarget(rest, rest.Action.Trim().ToLowerInvariant()),
                        "skipped", "Not run: an earlier step could not open the page.", 0, null));

                await page.WaitForTimeoutAsync(1200);
                await Task.WhenAny(Task.WhenAll(pending.ToArray()), Task.Delay(5000));

                // Independent of the plan: an error popup/toast on screen is evidence of the bug.
                if (!stepIssues.Any(i => i.StartsWith("Error shown on the page", StringComparison.Ordinal)))
                    foreach (var sel in ErrorUiSelectors)
                    {
                        var loc = page.Locator(sel).First;
                        if (await loc.IsVisibleAsync()) { stepIssues.Add($"Error shown on the page ({sel}){await VisibleTextAsync(loc)}."); break; }
                    }
            }

            var dir = Path.Combine(WebRoot, "screenshots");
            Directory.CreateDirectory(dir);
            var file = $"{t.TicketCode}_{runType}_{DateTime.UtcNow:yyyyMMddHHmmss}.png";
            try
            {
                await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(dir, file), FullPage = true });
                run.ScreenshotPath = "/screenshots/" + file;
            }
            catch (Exception ex) { notes.Add("Screenshot failed: " + FirstLine(ex.Message)); }
        }
        catch (Exception ex)
        {
            stepIssues.Add("Verification run error: " + FirstLine(ex.Message));
            log.LogWarning(ex, "Playwright run failed for {Code}", t.TicketCode);
        }
        finally
        {
            if (ctx != null) { try { await ctx.CloseAsync(); } catch { } }
        }

        var api = apiIssues.ToList();
        notes.AddRange(emptyLists.Distinct());
        notes.AddRange(aborted.Distinct());
        // Plan could not be followed and nothing else went wrong (no failing call, no error on screen): not evidence of a bug.
        var followFailed = !run.Inconclusive && planBroken && api.Count == 0 && !stepIssues.Any(i => i.StartsWith("Error shown on the page", StringComparison.Ordinal));
        if (followFailed) run.Inconclusive = true;
        run.Passed = !run.Inconclusive && stepIssues.Count == 0 && api.Count == 0;
        var sb = new StringBuilder(followFailed
            ? $"{VerificationRun.InconclusivePrefix} — the agent could not follow the reproduction steps (a control was not found or a step's selector was invalid), so nothing was verified:"
            : run.Inconclusive
            ? $"{VerificationRun.InconclusivePrefix} — the agent could not open or sign in to the page, so nothing was verified:"
            : run.Passed
                ? "PASS — all steps passed and no failing or empty API responses were observed."
                : "FAIL — issue reproduced:");
        foreach (var i in stepIssues) sb.Append("\n• ").Append(i);
        foreach (var a in api) sb.Append("\n• API: ").Append(a.Reason);
        if (!consoleErrors.IsEmpty) sb.Append($"\n• {consoleErrors.Count} browser console error(s).");
        foreach (var n in notes) sb.Append("\n· ").Append(n);
        run.Summary = sb.ToString();
        run.StepsJson = stepLog.Count == 0 ? null : System.Text.Json.JsonSerializer.Serialize(stepLog, JsonDefaults.Web);
        run.ConsoleErrors = consoleErrors.IsEmpty ? null : string.Join("\n", consoleErrors.Take(10));
        run.ApiCurl = api.Count > 0 ? api[0].Curl : lastCurl;
        run.ResponsePreview = api.Count > 0 ? api[0].Preview : lastPreview;
        log.LogInformation("Playwright {RunType} for {Code}: {Result}", runType, t.TicketCode, run.Passed ? "PASS" : "FAIL");
        return run;
    }

    private static async Task GotoAndSettleAsync(IPage page, string url)
    {
        await page.GotoAsync(url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 15000 });
        try { await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new PageWaitForLoadStateOptions { Timeout = 8000 }); } catch { }
    }

    /// Seeds the reporter's token into web storage before any page script runs (only on HRMS hosts) and adds it as
    /// a Bearer header to XHR/fetch calls to known HRMS/API hosts that don't already carry Authorization.
    private static async Task ApplyReporterSessionAsync(IBrowserContext ctx, ReporterSession s)
    {
        static string J(object? v) => System.Text.Json.JsonSerializer.Serialize(v);
        var tokenEntry = s.StorageKey != null && s.Storage is "localStorage" or "sessionStorage"
            ? new { storage = s.Storage, key = s.StorageKey, value = s.Token } : null;
        if (tokenEntry != null || s.LocalStorage?.Count > 0 || s.SessionStorage?.Count > 0)
        {
            // Seeds once per tab (guard flag in sessionStorage) so the app's own later writes are not overwritten.
            var script = $$"""
                (() => {
                  const hosts = {{J(s.AllowedHosts)}};
                  if (!hosts.includes(location.hostname)) return;
                  try {
                    if (sessionStorage.getItem('__supportAgentSeeded') === '1') return;
                    const ls = {{J(s.LocalStorage ?? new Dictionary<string, string>())}}, ss = {{J(s.SessionStorage ?? new Dictionary<string, string>())}};
                    for (const k of Object.keys(ls)) localStorage.setItem(k, ls[k]);
                    for (const k of Object.keys(ss)) sessionStorage.setItem(k, ss[k]);
                    const t = {{J(tokenEntry)}};
                    if (t) { const store = window[t.storage]; const cur = store.getItem(t.key); if (!cur || !cur.includes(t.value)) store.setItem(t.key, t.value); }
                    sessionStorage.setItem('__supportAgentSeeded', '1');
                  } catch (e) { }
                })();
                """;
            await ctx.AddInitScriptAsync(script);
        }

        if (string.IsNullOrEmpty(s.HeaderName)) return;   // the app reads the seeded token and sends its own header
        await ctx.RouteAsync("**/*", async route =>
        {
            var req = route.Request;
            if (req.ResourceType is "xhr" or "fetch" && Uri.TryCreate(req.Url, UriKind.Absolute, out var u) && s.AllowedHosts.Contains(u.Host))
            {
                var headers = new Dictionary<string, string>(req.Headers, StringComparer.OrdinalIgnoreCase);
                if (!headers.TryGetValue(s.HeaderName, out var existing) || string.IsNullOrWhiteSpace(existing) || existing.Trim() is "null" or "undefined" or "Bearer" or "Bearer null")
                {
                    headers[s.HeaderName] = s.HeaderPrefix + s.Token;
                    await route.ContinueAsync(new RouteContinueOptions { Headers = headers });
                    return;
                }
            }
            await route.ContinueAsync();
        });
    }

    private static async Task<bool> IsLoginPageAsync(IPage page, Project p) =>
        page.Url.Contains("login", StringComparison.OrdinalIgnoreCase)
        || (!string.IsNullOrWhiteSpace(p.LoginUrl) && page.Url.StartsWith(p.LoginUrl, StringComparison.OrdinalIgnoreCase))
        || await page.Locator(PasswordSel).First.IsVisibleAsync();

    /// null = page usable (already authenticated, logged in now, or no credentials configured); otherwise the blocking reason.
    private async Task<string?> EnsureLoggedInAsync(IPage page, IBrowserContext ctx, Project p, string authPath, string authRel, List<string> notes, bool saveState = true)
    {
        if (!await IsLoginPageAsync(page, p)) return null;
        if (string.IsNullOrWhiteSpace(p.TestUsername) || string.IsNullOrWhiteSpace(p.TestPassword))
        {
            return "The HRMS asked for a login, but there is no valid reporter session and no test login in Project Master — the page could not be checked.";
        }

        var visible = new LocatorFilterOptions { Visible = true };
        var password = page.Locator(PasswordSel).Filter(visible).First;
        if (!await password.IsVisibleAsync() && !string.IsNullOrWhiteSpace(p.LoginUrl))
            await GotoAndSettleAsync(page, p.LoginUrl);
        var startedOnLoginUrl = page.Url.Contains("login", StringComparison.OrdinalIgnoreCase);

        try
        {
            await page.Locator(UsernameSel).Filter(visible).First.FillAsync(p.TestUsername);
            await password.FillAsync(p.TestPassword);
            var submit = page.Locator(SubmitSel).Filter(visible).First;
            if (await submit.CountAsync() > 0) await submit.ClickAsync();
            else await password.PressAsync("Enter");
            await page.WaitForFunctionAsync(LoginDoneJs, startedOnLoginUrl, new PageWaitForFunctionOptions { Timeout = 10000 });
        }
        catch (Exception ex)
        {
            return $"Auto-login as '{p.TestUsername}' failed (still on the login page after 10s): {FirstLine(ex.Message)}";
        }

        try { await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new PageWaitForLoadStateOptions { Timeout = 8000 }); } catch { }
        if (!saveState)
        {
            notes.Add($"Auto-login as '{p.TestUsername}' succeeded (session not saved because the reporter's token was injected in this run).");
            return null;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(authPath)!);
        await ctx.StorageStateAsync(new BrowserContextStorageStateOptions { Path = authPath });
        notes.Add($"Auto-login as '{p.TestUsername}' succeeded; session saved to {authRel}.");
        log.LogInformation("Auto-login succeeded for {Project}; storage state saved to {Path}", p.ProjectCode, authPath);
        return null;
    }

    private static bool IsApi(IRequest r) => r.ResourceType is "xhr" or "fetch";

    /// Playwright selector parse errors (a malformed plan step, not an HRMS fault).
    private static readonly Regex InvalidSelectorRx = new(
        @"while parsing (css )?selector|Unexpected token .* selector|is not a valid selector|Unknown engine", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// A list part that uses a non-CSS engine (text=/role=/xpath=…) or is a bare XPath.
    private static readonly Regex EngineSelectorRx = new(
        @"^(text|role|xpath|id|data-testid|css|internal:[a-z-]+)\s*=|^//|^\(//", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// Playwright cannot mix engines in one comma list (".swal2-popup, text=/Oops!/i" is a CSS parse error), so such a
    /// list is split at its top-level commas and the parts are OR-ed. Plain CSS lists are passed through unchanged.
    internal static ILocator Loc(IPage page, string selector)
    {
        var parts = SplitSelectorList(selector);
        if (parts.Count < 2 || !parts.Any(p => EngineSelectorRx.IsMatch(p))) return page.Locator(selector);
        var loc = page.Locator(parts[0]);
        foreach (var p in parts.Skip(1)) loc = loc.Or(page.Locator(p));
        return loc;
    }

    /// Splits at commas outside quotes, brackets/parentheses and text=/regex/ literals.
    internal static List<string> SplitSelectorList(string selector)
    {
        var parts = new List<string>();
        var cur = new StringBuilder();
        char quote = '\0';
        int depth = 0;
        bool inRegex = false;
        for (var i = 0; i < selector.Length; i++)
        {
            var c = selector[i];
            if (inRegex)
            {
                cur.Append(c);
                if (c == '\\' && i + 1 < selector.Length) cur.Append(selector[++i]);
                else if (c == '/') inRegex = false;
                continue;
            }
            if (quote != '\0')
            {
                cur.Append(c);
                if (c == '\\' && i + 1 < selector.Length) cur.Append(selector[++i]);
                else if (c == quote) quote = '\0';
                continue;
            }
            switch (c)
            {
                case '\'' or '"': quote = c; break;
                case '(' or '[': depth++; break;
                case ')' or ']': depth = Math.Max(0, depth - 1); break;
                case '/' when Regex.IsMatch(cur.ToString().TrimStart(), @"^text\s*=\s*$", RegexOptions.IgnoreCase): inRegex = true; break;
                case ',' when depth == 0:
                    if (cur.ToString().Trim() is { Length: > 0 } part) parts.Add(part);
                    cur.Clear();
                    continue;
            }
            cur.Append(c);
        }
        if (cur.ToString().Trim() is { Length: > 0 } last) parts.Add(last);
        return parts;
    }

    private static readonly Regex WriteActionRx = JourneyAnalyzer.WriteControlRx;

    private static readonly Regex MissingDataRx = new(
        @"\b(no|not|empty|blank|missing|zero|nothing)\b[^.]{0,40}\b(data|record|records|rows?|list|items?|results?|entries|values?|options?|showing|shown|loading|loaded|coming|displayed|visible|populat\w*)\b" +
        @"|\b(data|list|records?|rows?|items?|dropdown|table|grid)\b[^.]{0,40}\b(empty|blank|missing|not (coming|loading|showing|shown|visible|displayed|populat\w*))\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// True when the reporter complains about missing data ("data not loading", "no records", "list is empty"…).
    public static bool ReportsMissingData(string? description) => !string.IsNullOrWhiteSpace(description) && MissingDataRx.IsMatch(description);

    /// Plan steps that only make sense if data should be there (dropdown options, table/list rows).
    private static bool ExpectsData(ReproStep s) =>
        s.Action.Equals("assertDropdownNotEmpty", StringComparison.OrdinalIgnoreCase) ||
        (s.Action.Equals("assertVisible", StringComparison.OrdinalIgnoreCase) && s.Selector is { } sel &&
         Regex.IsMatch(sel, @"tbody\s+tr|\btr\b|mat-row|\[role=['""]?row|\.row\b|list-item|grid-row", RegexOptions.IgnoreCase) &&
         !Regex.IsMatch(sel, @"dashboard|card", RegexOptions.IgnoreCase));

    private static bool IsEmptyList(string body)
    {
        var b = Regex.Replace(body ?? "", @"\s+", "");
        return b == "[]" || Regex.IsMatch(b, "\"(data|items|result|results|records)\":\\[\\]", RegexOptions.IgnoreCase);
    }

    private async Task<string> BuildCurlAsync(IRequest req)
    {
        static string Esc(string s) => s.Replace("'", "'\\''");
        var headers = await req.AllHeadersAsync();
        var sb = new StringBuilder($"curl -X {req.Method} '{Esc(req.Url)}'");
        foreach (var (k, v) in headers)
        {
            var key = k.ToLowerInvariant();
            if (SkipHeaders.Contains(key) || key.StartsWith("sec-") || key.StartsWith(':')) continue;
            var val = _mask && key is "authorization" or "cookie" or "x-api-key" or "x-xsrf-token" ? "***MASKED***" : v;
            sb.Append($" \\\n  -H '{Esc(k)}: {Esc(val)}'");
        }
        if (!string.IsNullOrEmpty(req.PostData)) sb.Append($" \\\n  --data-raw '{Esc(req.PostData)}'");
        return sb.ToString();
    }

    private static string FirstLine(string s) => s.Split('\n', 2)[0].Trim();

    private static string Trunc(string s, int n) => s.Length <= n ? s : s[..n] + "…";

    /// What a step acted on, safe to show: the URL or selector; typed values are never stored ("[typed N chars]").
    private static string? StepTarget(ReproStep s, string action) => action switch
    {
        "goto" => s.Url ?? s.Value,
        "fill" => $"{s.Selector} ← [typed {(s.Value ?? "").Length} chars]",
        "select" or "selectoption" => $"{s.Selector} ← {s.Value}",
        _ => s.Selector
    };

    /// Viewport screenshot after one step (null if it could not be taken; a failed screenshot never fails the run).
    private async Task<string?> StepScreenshotAsync(IPage page, string code, string runType, int index)
    {
        try
        {
            var dir = Path.Combine(WebRoot, "screenshots");
            Directory.CreateDirectory(dir);
            var file = $"{code}_{runType}_{DateTime.UtcNow:yyyyMMddHHmmss}_s{index:00}.png";
            await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(dir, file), Timeout = 8000 });
            return "/screenshots/" + file;
        }
        catch (Exception ex) { log.LogDebug("Step screenshot {Index} failed: {Msg}", index, ex.Message); return null; }
    }

    public async ValueTask DisposeAsync()
    {
        if (_browser != null) { try { await _browser.CloseAsync(); } catch { } }
        _pw?.Dispose();
    }
}
