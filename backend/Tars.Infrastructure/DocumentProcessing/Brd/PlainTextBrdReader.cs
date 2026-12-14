using System.Text;
using System.Text.RegularExpressions;

using Tars.Domain.Common;
using Tars.Domain.Entities;
using Tars.Domain.Exceptions;

namespace Tars.Infrastructure.DocumentProcessing.Brd;

/// <summary>
/// .txt / .md BRDs. Strict decoding (Reader's PlainTextExtractor): invalid UTF-8 is rejected instead of being
/// indexed as mojibake. UTF-16 with a BOM (Notepad's "Unicode") is accepted. A form feed (\f) starts a new page.
/// </summary>
public static partial class PlainTextBrdReader
{
    [GeneratedRegex(@"^\|?\s*:?-{3,}:?\s*(\|\s*:?-{3,}:?\s*)*\|?$")]
    private static partial Regex MarkdownTableRule();

    public static BrdReadResult Read(byte[] data, bool markdown)
    {
        var text = Decode(data);
        var blocks = new List<BrdBlock>();
        string? section = null;
        var pages = text.Split('\f');
        for (var p = 0; p < pages.Length; p++)
        {
            var current = new StringBuilder();
            void Flush() { if (current.Length > 0) { blocks.Add(new BrdBlock(p + 1, section, current.ToString())); current.Clear(); } }

            foreach (var raw in pages[p].Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                var trimmed = line.Trim();
                if (markdown && MarkdownTableRule().IsMatch(trimmed)) continue;            // |---|---| separator rows
                if (trimmed.Length > 0 && (markdown ? trimmed.StartsWith('#') : true) && HeadingDetector.IsHeading(trimmed, out var title))
                {
                    Flush();
                    section = title;
                    continue;
                }
                current.Append(markdown ? StripInlineMarkdown(line) : line).Append('\n');
            }
            Flush();
        }
        return new BrdReadResult(blocks, pages.Length, 0, 0, []);
    }

    private static string Decode(byte[] data)
    {
        if (BrdFileType.IsUtf16Bom(data)) return (data[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode).GetString(data, 2, data.Length - 2);
        try
        {
            var start = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;   // UTF-8 BOM
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(data, start, data.Length - start);
        }
        catch (DecoderFallbackException)
        {
            throw new BrdReadException("This text file is not UTF-8 (it looks like an ANSI/Windows-1252 file). Save it as UTF-8 and upload again.");
        }
    }

    [GeneratedRegex(@"(\*\*|__)(?<t>.+?)\1")]
    private static partial Regex Bold();

    [GeneratedRegex(@"\[(?<t>[^\]]+)\]\([^)]+\)")]
    private static partial Regex Link();

    private static string StripInlineMarkdown(string line) => Link().Replace(Bold().Replace(line, "${t}"), "${t}");
}
