using System.Text;
using System.Text.RegularExpressions;

namespace Tars.Domain.Common;

/// <summary>One spoken part of a narration: the intro (StepNumber 0) or a step (1-based), and where it sits in the script.</summary>
public sealed record NarrationPart(int StepNumber, string Text, int Start, int Length);

public sealed record NarrationScriptResult(string Script, IReadOnlyList<NarrationPart> Parts);

/// <summary>Turns a stored answer (markdown text + "[Tag] 3. …" steps) into plain text to be read aloud.</summary>
public static partial class NarrationScript
{
    public const string Separator = "\n\n";

    public static NarrationScriptResult Build(string? answer, IReadOnlyList<string> steps, int maxChars)
    {
        var sb = new StringBuilder();
        var parts = new List<NarrationPart>();

        bool Add(int stepNumber, string text)
        {
            if (text.Length == 0) return true;
            var sep = sb.Length == 0 ? "" : Separator;
            var room = maxChars - sb.Length - sep.Length;
            if (text.Length > room)
            {
                // Only the first part is shortened; later parts that do not fit are dropped whole.
                if (parts.Count > 0) return false;
                text = CutAtSentence(text, room);
                if (text.Length == 0) return false;
            }
            sb.Append(sep);
            parts.Add(new NarrationPart(stepNumber, text, sb.Length, text.Length));
            sb.Append(text);
            return true;
        }

        Add(0, Clean(answer ?? ""));

        string? prevTag = null;
        for (var i = 0; i < steps.Count; i++)
        {
            var raw = steps[i].Trim();
            var m = TagRx().Match(raw);
            var tag = m.Success ? m.Groups[1].Value.Trim() : null;
            var body = Clean(NumberRx().Replace(m.Success ? m.Groups[2].Value : raw, ""));
            if (body.Length == 0) continue;
            var lead = tag is not null && tag != prevTag ? EndSentence(Clean(tag)) + " " : "";
            prevTag = tag;
            if (!Add(i + 1, $"{lead}Step {i + 1}. {EndSentence(body)}")) break;
        }

        return new NarrationScriptResult(sb.ToString(), parts);
    }

    /// <summary>Strips markdown, citation marks and line structure so the voice reads clean sentences.</summary>
    public static string Clean(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n')
            .Select(l => BulletRx().Replace(HeadingRx().Replace(l.Trim(), ""), ""))
            .Where(l => l.Length > 0)
            .Select(EndSentenceIfHeadingLike);
        var s = string.Join(" ", lines);
        s = LinkRx().Replace(s, "$1");
        s = CitationRx().Replace(s, "");
        s = s.Replace("**", "").Replace("__", "").Replace("`", "");
        return SpacesRx().Replace(s, " ").Replace(" .", ".").Replace(" ,", ",").Trim();
    }

    private static string EndSentenceIfHeadingLike(string line) =>
        line.Length > 0 && !".!?:;,".Contains(line[^1]) ? line + "." : line;

    private static string EndSentence(string s) => s.Length > 0 && !".!?".Contains(s[^1]) ? s.TrimEnd(':', ';', ',') + "." : s;

    private static string CutAtSentence(string text, int max)
    {
        if (max <= 0) return "";
        var slice = text[..Math.Min(max, text.Length)];
        var end = slice.LastIndexOfAny(['.', '!', '?']);
        return end > 0 ? slice[..(end + 1)] : slice.TrimEnd();
    }

    [GeneratedRegex(@"^\[([^\]]{2,64})\]\s*(.+)$", RegexOptions.Singleline)]
    private static partial Regex TagRx();

    [GeneratedRegex(@"^(?:step\s*)?\d{1,3}\s*[.):]\s+", RegexOptions.IgnoreCase)]
    private static partial Regex NumberRx();

    [GeneratedRegex(@"^#{1,6}\s+")]
    private static partial Regex HeadingRx();

    [GeneratedRegex(@"^(?:[-*•]|\d{1,3}[.)])\s+")]
    private static partial Regex BulletRx();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]*\)")]
    private static partial Regex LinkRx();

    // [1], [S2], [^3] style citation markers
    [GeneratedRegex(@"\s?\[\^?[A-Za-z]?\d{1,3}\]")]
    private static partial Regex CitationRx();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpacesRx();
}
