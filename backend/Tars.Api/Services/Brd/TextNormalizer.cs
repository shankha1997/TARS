using System.Text;
using System.Text.RegularExpressions;

namespace Tars.Api.Services.Brd;

/// <summary>
/// One canonical form for all BRD text, whether PdfPig, Gemini OCR, Word or a .txt file produced it.
/// Ported from D:\Reader (StorybookAgent.Application/Text/TextNormalizer.cs).
/// </summary>
public static partial class TextNormalizer
{
    [GeneratedRegex(@"[ \t\u00A0]+")]
    private static partial Regex HorizontalWhitespace();

    [GeneratedRegex(@" *\n *")]
    private static partial Regex SpacesAroundNewline();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex ExcessBlankLines();

    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        // NFC: Hindi/Bengali vowel signs can arrive precomposed or decomposed; NFC picks one spelling
        // so the ticket query and the BRD text compare (and embed) the same way.
        var s = text.Normalize(NormalizationForm.FormC);
        s = s.Replace("\r\n", "\n").Replace('\r', '\n');
        s = HorizontalWhitespace().Replace(s, " ");
        s = SpacesAroundNewline().Replace(s, "\n");
        s = ExcessBlankLines().Replace(s, "\n\n");

        // ZWNJ / ZWJ (U+200C / U+200D) are kept on purpose: they change how Indic letters join.
        return s.Trim();
    }
}
