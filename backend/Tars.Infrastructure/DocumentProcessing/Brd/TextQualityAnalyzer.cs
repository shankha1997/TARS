using System.Globalization;

using Tars.Domain.Common;
using Tars.Domain.Entities;
using Tars.Domain.Exceptions;

namespace Tars.Infrastructure.DocumentProcessing.Brd;

public enum PageTextKind { Readable, Blank, ImageOnly, Garbled }

/// <summary>Verdict for one PDF page: keep PdfPig's text, or send the page to OCR?</summary>
public sealed record PageAssessment(bool NeedsOcr, string Reason, PageTextKind Kind);

/// <summary>
/// Decides whether a PDF page's text layer can be trusted. Ported from D:\Reader
/// (StorybookAgent.Infrastructure/Parsing/TextQualityAnalyzer.cs) without the language-hint check
/// (TARS has no per-BRD language setting):
///  1. scanned page   — almost no text but at least one image;
///  2. unmapped glyphs — U+FFFD, private-use or control characters;
///  3. legacy font     — pre-Unicode Indic fonts (Bijoy "...MJ", Kruti Dev, DevLys, Chanakya, Walkman, Shusha);
///  4. visual order    — vowel signs detached from their letters ("िक" instead of "कि").
/// </summary>
public static class TextQualityAnalyzer
{
    private const int MinMeaningfulChars = 20;
    private static readonly string[] LegacyFontMarkers = ["Bijoy", "Kruti", "DevLys", "Chanakya", "Walkman", "Shusha"];

    public static PageAssessment Assess(string text, IEnumerable<string> fontNames, int imageCount)
    {
        var meaningful = text.Count(c => !char.IsWhiteSpace(c));

        if (meaningful < MinMeaningfulChars)
            return imageCount > 0
                ? new PageAssessment(true, $"only {meaningful} text characters but {imageCount} image(s): looks scanned", PageTextKind.ImageOnly)
                : new PageAssessment(false, "blank page", PageTextKind.Blank);

        var broken = text.Count(c => c == '\uFFFD' || (c >= '\uE000' && c <= '\uF8FF') || (char.IsControl(c) && c is not ('\n' or '\r' or '\t')));
        if (broken > meaningful * 0.02)
            return new PageAssessment(true, $"{broken} unmapped/private-use characters", PageTextKind.Garbled);

        var legacy = fontNames.Select(BaseFontName).FirstOrDefault(IsLegacyFont);
        if (legacy is not null)
            return new PageAssessment(true, $"legacy non-Unicode font '{legacy}'", PageTextKind.Garbled);

        var detached = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var cat = char.GetUnicodeCategory(text[i]);
            var isMark = cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
            if (isMark && (i == 0 || char.IsWhiteSpace(text[i - 1]) || char.IsPunctuation(text[i - 1]))) detached++;
        }
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (detached >= 3 && detached > words * 0.02)
            return new PageAssessment(true, $"{detached} vowel signs detached from their letters (visual-order text)", PageTextKind.Garbled);

        return new PageAssessment(false, "text layer looks valid", PageTextKind.Readable);
    }

    /// <summary>"ABCDEF+SutonnyMJ-Bold" → "SutonnyMJ" (the 6-letter prefix marks an embedded subset).</summary>
    private static string BaseFontName(string fontName)
    {
        var name = fontName;
        var plus = name.IndexOf('+');
        if (plus >= 0) name = name[(plus + 1)..];
        var cut = name.IndexOfAny([',', '-']);
        return cut > 0 ? name[..cut] : name;
    }

    private static bool IsLegacyFont(string baseName) =>
        baseName.EndsWith("MJ", StringComparison.OrdinalIgnoreCase) ||
        LegacyFontMarkers.Any(m => baseName.Contains(m, StringComparison.OrdinalIgnoreCase));
}
