using System.Text.RegularExpressions;

namespace Tars.Api.Services;

/// Deterministic half of document requests (spec docs/sdd/specs/assistant-intents-and-documents.md AC-1, AC-4, AC-5):
/// spots an explicit "give me / share / download the SOP…" request and ranks the project's uploaded documents for it.
/// The answer model classifies intent and picks documents with the whole conversation; this is the safety net when the model
/// is unavailable, when the out-of-knowledge gate would otherwise reply, and the check that a picked document really fits.
public static partial class DocumentMatcher
{
    public sealed record Doc(int ModuleId, string ModuleName, string FileName);

    // "give me / share / send / download / provide / attach / email / get me … SOP|PDF|manual|document…", "I need the … SOP",
    // "where can I find / download the … manual", or a bare "Cluster Master SOP". Questions about doing something with a file
    // ("Which file types can I attach as a supporting document?") are not requests for a document.
    [GeneratedRegex(@"^(please\s+)?((can|could|would|will)\s+(you|u)\s+)?(please\s+)?(give|share|send|download|provide|attach|email|mail|forward|get|show)\s+(me|us)?\b.*\b(sop|sops|pdf|pdfs|manual|manuals|document|documents|doc|docs|guide|guideline|guidelines|brd|brds|prd|prds|handbook|file|files)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex AskForDocument();

    [GeneratedRegex(@"^(i|we)\s+(need|want|would\s+like|require)\s+(the|a|an|our|this|that)?\b.*\b(sop|pdf|manual|document|doc|guide|brd|prd|handbook)s?\b", RegexOptions.IgnoreCase)]
    private static partial Regex NeedDocument();

    [GeneratedRegex(@"^(where|how)\s+(can|do|could)\s+i\s+(find|get|download|see|open)\s+.*\b(sop|pdf|manual|document|doc|guide|brd|prd|handbook)s?\b", RegexOptions.IgnoreCase)]
    private static partial Regex WhereIsDocument();

    [GeneratedRegex(@"^[\w\s\-&/]{0,60}\b(sop|pdf|manual|brd|prd|handbook|help\s+document)s?\s*[?.!]*$", RegexOptions.IgnoreCase)]
    private static partial Regex BareDocumentName();

    [GeneratedRegex(@"\b(file\s+types?|attach(ed|ing)?\s+(a|the)?\s*supporting|supporting\s+document|upload\s+(a|the)?\s*(file|document))\b", RegexOptions.IgnoreCase)]
    private static partial Regex AboutAttachingFiles();

    /// True when the message plainly asks to be given a document (not how to do something, not about attaching files).
    public static bool LooksLikeDocumentRequest(string? message)
    {
        var s = (message ?? "").Trim();
        if (s.Length == 0 || AboutAttachingFiles().IsMatch(s)) return false;
        if (Regex.IsMatch(s, @"^(how|what|which|why|when|who)\b", RegexOptions.IgnoreCase) && !WhereIsDocument().IsMatch(s)) return false;
        return AskForDocument().IsMatch(s) || NeedDocument().IsMatch(s) || WhereIsDocument().IsMatch(s) || BareDocumentName().IsMatch(s);
    }

    /// Document type the message asks for, matched against file names: "sop" (also manual / help document / guide / process
    /// document), "brd", "prd", or null when it does not say.
    public static string? RequestedType(string? message)
    {
        var s = (message ?? "").ToLowerInvariant();
        if (Regex.IsMatch(s, @"\bbrds?\b|business\s+requirement")) return "brd";
        if (Regex.IsMatch(s, @"\bprds?\b|product\s+requirement")) return "prd";
        if (Regex.IsMatch(s, @"\bsops?\b|standard\s+operating|\bmanuals?\b|help\s+doc|\bguide\b|user\s+guide|process\s+doc|procedure|how-to")) return "sop";
        return null;
    }

    private static readonly HashSet<string> Generic =
    [
        "give", "share", "send", "download", "provide", "attach", "email", "mail", "forward", "get", "show", "please", "can", "could",
        "would", "will", "you", "the", "for", "and", "our", "this", "that", "need", "want", "like", "require", "where", "how", "find",
        "open", "see", "with", "about", "from", "official", "latest", "copy", "version", "link", "full", "complete", "whole", "entire",
        "sop", "sops", "pdf", "pdfs", "manual", "manuals", "document", "documents", "doc", "docs", "guide", "guideline", "guidelines",
        "brd", "brds", "prd", "prds", "handbook", "file", "files", "help", "process", "standard", "operating", "procedure",
        "business", "requirement", "requirements", "product", "user", "module", "screen", "page"
    ];

    /// Topic words of a message ("Give me the SOP of cluster" → "clust"), 5-letter prefixes so "clusters" matches "cluster".
    public static List<string> TopicTerms(string? text) =>
        Regex.Matches((text ?? "").ToLowerInvariant(), "[a-z0-9]+").Select(m => m.Value)
            .Where(w => w.Length >= 3 && !Generic.Contains(w)).Select(w => w.Length > 5 ? w[..5] : w).Distinct().ToList();

    private static bool HasType(Doc d, string type) => Regex.IsMatch(Path.GetFileNameWithoutExtension(d.FileName).ToLowerInvariant(), $@"(^|[^a-z]){type}([^a-z]|$)");

    /// Best documents for the request, best first; several only when they tie. Topic words come from the message, or — when it
    /// has none ("Give me the SOP") — from the conversation's anchored module/documents, then from the context. Empty when nothing fits.
    public static List<Doc> Match(
        string message,
        IReadOnlyList<Doc> docs,
        string? context = null,
        int? anchoredModuleId = null,
        IReadOnlySet<string>? anchoredDocuments = null)
    {
        var topic = TopicTerms(message);
        var type = RequestedType(message);
        var pool = type is null ? docs.ToList() : docs.Where(d => HasType(d, type)).ToList();
        if (pool.Count == 0) return [];

        if (topic.Count == 0)
        {
            if (anchoredModuleId is int aid)
            {
                var modDocs = pool.Where(d => d.ModuleId == aid).ToList();
                if (modDocs.Count == 1) return modDocs;
                if (modDocs.Count > 1)
                {
                    if (anchoredDocuments is { Count: > 0 })
                    {
                        var cited = modDocs.Where(d => anchoredDocuments.Contains(d.FileName)).ToList();
                        if (cited.Count > 0) return cited;
                    }
                    return modDocs;
                }
            }
            if (anchoredDocuments is { Count: > 0 })
            {
                var cited = pool.Where(d => anchoredDocuments.Contains(d.FileName)).ToList();
                if (cited.Count > 0) return cited;
            }
            topic = TopicTerms(context);
            if (topic.Count == 0) return pool.Count == 1 ? pool : [];
        }

        var scored = pool.Select(d =>
        {
            var terms = TopicTerms($"{d.ModuleName} {Path.GetFileNameWithoutExtension(d.FileName)}").ToHashSet();
            var score = topic.Count(terms.Contains) / (double)topic.Count;
            if (score > 0)
            {
                if (anchoredDocuments is not null && anchoredDocuments.Contains(d.FileName)) score += 0.02;
                else if (anchoredModuleId is int aid && d.ModuleId == aid) score += 0.01;
            }
            return (Doc: d, Score: score);
        }).Where(x => x.Score > 0).ToList();
        if (scored.Count == 0) return [];
        var best = scored.Max(x => x.Score);
        return scored.Where(x => Math.Abs(x.Score - best) < 1e-9).Select(x => x.Doc).ToList();
    }
}
