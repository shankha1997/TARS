using System.Text.RegularExpressions;

namespace Tars.Api.Services;

/// Plain requests for TARS to act in the HRMS ("Please add a new store", "Can you create a cluster?") and questions about
/// whether it did ("Did you create the cluster?"). The answer model classifies intent with the conversation; these rules catch
/// the unmistakable phrasings it sometimes reads as how-to questions (spec assistant-intents-and-documents.md AC-1/AC-2).
public static partial class IntentRules
{
    private const string Verbs = @"create|add|make|set\s*up|update|edit|change|modify|delete|remove|approve|reject|submit|raise|assign|map|unmap|activate|deactivate|cancel|register|onboard|transfer|apply|generate|close|reopen";

    // "please add …", "add a new store for me", "can/could/would you (please) create …", "I want you to approve …"
    [GeneratedRegex(@"^(please\s+)?(" + Verbs + @")\b(?!.*\?\s*$)|^(please\s+)?(can|could|would|will)\s+(you|u)\s+(please\s+)?(" + Verbs + @")\b|^(i\s+(want|need)\s+you\s+to|go\s+ahead\s+and)\s+(" + Verbs + @")\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex ActionRequest();

    [GeneratedRegex(@"^(did|have|has)\s+(you|u|it)\s+((" + Verbs + @")(e?d)?|done|finished|completed)\b|^(is|was)\s+(it|the\s+\w+)\s+(created|added|updated|deleted|approved|submitted|raised|done)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex ActionStatus();

    public static bool LooksLikeActionRequest(string? message)
    {
        var s = (message ?? "").Trim();
        return s.Length > 0 && !DocumentMatcher.LooksLikeDocumentRequest(s) && ActionRequest().IsMatch(s);
    }

    public static bool LooksLikeActionStatus(string? message) => ActionStatus().IsMatch((message ?? "").Trim());
}
