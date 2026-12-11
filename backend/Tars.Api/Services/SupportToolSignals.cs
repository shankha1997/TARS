using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Tars.Api.Services;

/// What TARS knows about its own support window, used to tell "the support window broke" apart from
/// "the HRMS page broke" (spec support-tool-issues).
public static class SupportToolSignals
{
    /// When this API process started (UTC). A report filed soon after may be about requests lost during the restart.
    public static readonly DateTime StartedAtUtc = Process.GetCurrentProcess().StartTime.ToUniversalTime();

    public static readonly TimeSpan RecentRestart = TimeSpan.FromMinutes(10);

    /// "The support service restarted at 08:53 UTC, 1 min before this report." when the API started shortly before the ticket.
    public static string? RestartNote(DateTime ticketCreatedAtUtc)
    {
        var gap = ticketCreatedAtUtc - StartedAtUtc;
        if (gap < TimeSpan.Zero || gap > RecentRestart) return null;
        var minutes = (int)Math.Round(gap.TotalMinutes);
        return $"The support service restarted at {StartedAtUtc:HH:mm} UTC, {(minutes < 1 ? "less than a minute" : minutes == 1 ? "1 min" : $"{minutes} min")} before this report.";
    }

    // The support window's own words and names. "Submit stuck" alone is not here: HRMS forms have Submit buttons too.
    private static readonly Regex SupportWindowRx = new(
        @"\b(help\s*(assistant|window|chat|bot)|support\s*(window|service|tool|agent|chat|button)|chat\s*bot|chatbot|tars|ai\s*(assistant|helper|chat)|" +
        @"report\s*(a\s*)?(bug|issue)\s*(button|window|form|dialog|popup)?\s*(is\s*)?(stuck|hang|hung|frozen|not\s+working|spinning|loading)|" +
        @"writing\s+an\s+answer|could\s*n[o']?t\s+reach\s+(the\s+)?support|submitting…|submitting\.\.\.|sending…|sending\.\.\.)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex StuckRx = new(
        @"\b(stuck|hang|hangs|hung|frozen|freez\w*|not\s+responding|keeps?\s+loading|spinning|never\s+(finish|complete|load)\w*|could\s*n[o']?t\s+submit|can'?t\s+submit|not\s+submitt?ing)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool NamesSupportWindow(string? description) => !string.IsNullOrWhiteSpace(description) && SupportWindowRx.IsMatch(description);

    public static bool SoundsStuck(string? description) => !string.IsNullOrWhiteSpace(description) && StuckRx.IsMatch(description);

    private static readonly Regex VagueRx = new(
        @"\b(not\s+working|does\s*n[o']?t\s+work|is\s*n[o']?t\s+working|not\s+loading|broken|issue|problem|error|bug|wrong|help|down|stuck)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SpecificRx = new(
        @"\b(drop-?down|list|table|grid|row|column|button|field|filter|search|save|submit|approve|reject|upload|download|export|popup|dialog|tab|date|report\s+of|total|amount|balance|\d{3})\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// "App not working", "error", "page not loading": no feature or symptom named.
    public static bool IsVague(string? description)
    {
        var d = (description ?? "").Trim();
        if (d.Length == 0) return true;
        var words = Regex.Matches(d, @"\p{L}[\p{L}'’-]*").Count;
        if (SpecificRx.IsMatch(d)) return false;
        return words <= 3 || (words <= 8 && VagueRx.IsMatch(d));
    }
}
