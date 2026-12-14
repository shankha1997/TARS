using System.Text.RegularExpressions;

using Tars.Domain.Common;
using Tars.Domain.Entities;
using Tars.Domain.Exceptions;

namespace Tars.Infrastructure.DocumentProcessing.Brd;

/// <summary>
/// Recognises BRD section headings from text alone (Markdown, plain text, OCR output).
/// PDF and DOCX readers add layout evidence (font size, bold, Word heading styles) on top of this.
/// </summary>
public static partial class HeadingDetector
{
    [GeneratedRegex(@"^#{1,6}\s+(?<t>.+?)\s*#*\s*$")]
    private static partial Regex Markdown();

    // "3.2 Leave balance", "4.1.3. Approval matrix" — two or more number levels.
    [GeneratedRegex(@"^(?<n>\d{1,2}(\.\d{1,2}){1,4})\.?\s+(?<t>\S.*)$")]
    private static partial Regex MultiLevelNumber();

    // "Section 4 – Leave rules", "Annexure A: Holiday list", "Chapter 2"
    [GeneratedRegex(@"^(section|chapter|module|annexure|appendix|part)\s+[\dA-Z]{1,4}\b.*$", RegexOptions.IgnoreCase)]
    private static partial Regex Keyword();

    /// <summary>True when the line reads as a heading; <paramref name="title"/> is the clean heading text.</summary>
    public static bool IsHeading(string line, out string title)
    {
        title = "";
        var s = line.Trim();
        if (s.Length is 0 or > 120) return false;

        var md = Markdown().Match(s);
        if (md.Success) { title = Clean(md.Groups["t"].Value); return title.Length > 0; }

        if (EndsLikeSentence(s) || WordCount(s) > 14 || s.Contains(" | ", StringComparison.Ordinal)) return false;

        if (MultiLevelNumber().IsMatch(s) || Keyword().IsMatch(s)) { title = Clean(s); return true; }

        if (IsAllCaps(s)) { title = Clean(s); return true; }
        return false;
    }

    /// <summary>Short, no sentence punctuation at the end, has letters: the shape a heading must have before layout evidence counts.</summary>
    public static bool HasHeadingShape(string line)
    {
        var s = line.Trim();
        return s.Length is >= 2 and <= 120 && WordCount(s) <= 14 && !EndsLikeSentence(s) && s.Any(char.IsLetter) && !IsPageFurniture(s)
               && !StartsLowercase(s) && !s.Contains(" | ", StringComparison.Ordinal);
    }

    /// <summary>A line starting with a lowercase letter continues the previous line ("to", "author)"): never a heading.</summary>
    private static bool StartsLowercase(string s)
    {
        var first = s.FirstOrDefault(char.IsLetterOrDigit);
        return char.IsLower(first);
    }

    /// <summary>"Page 3", "Page 3 of 12", "- 3 -", "3/12": running page numbers, never content.</summary>
    public static bool IsPageFurniture(string line) => PageNumberLine().IsMatch(line.Trim());

    [GeneratedRegex(@"^(page\s*)?[-–—]?\s*\d{1,4}\s*([-–—]|(of|/)\s*\d{1,4})?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex PageNumberLine();

    private static bool EndsLikeSentence(string s) => s[^1] is '.' or ',' or ';' or '!' or '?' or '।' && !s.EndsWith("...", StringComparison.Ordinal);

    private static int WordCount(string s) => s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    private static bool IsAllCaps(string s)
    {
        var letters = s.Where(char.IsLetter).ToList();
        if (letters.Count < 4 || s.Length > 70 || WordCount(s) > 8) return false;
        var latin = letters.Where(c => c < 0x250).ToList();
        return latin.Count >= 4 && latin.Count(char.IsUpper) >= latin.Count * 0.9;
    }

    private static string Clean(string s) => s.Trim().TrimEnd(':').Trim();
}
