using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Tars.Api.Services.Brd;

/// <summary>An extracted diagram, flowchart or screenshot paired with its page, section and caption.</summary>
public sealed record BrdImage(
    int Page,
    int OrderOnPage,
    string? Section,
    string? Caption,
    string ContentType,
    int Width,
    int Height,
    string Sha256,
    byte[] Bytes,
    double VerticalPosition);

/// <summary>A run of BRD text from one page that belongs to one section (heading). Heading lines themselves are not in <see cref="Text"/>.</summary>
public sealed record BrdBlock(int Page, string? Section, string Text, IReadOnlyList<int> ImageIndexes)
{
    public BrdBlock(int page, string? section, string text) : this(page, section, text, []) { }
}

/// <summary>A retrievable piece of a BRD: stays inside one section and remembers its page span for citations.</summary>
public sealed record BrdChunk(string? Section, int StartPage, int EndPage, string Text, IReadOnlyList<int> ImageIndexes)
{
    public BrdChunk(string? section, int startPage, int endPage, string text) : this(section, startPage, endPage, text, []) { }
}

/// <summary>Everything read from one BRD file.</summary>
public sealed record BrdReadResult(
    IReadOnlyList<BrdBlock> Blocks,
    int PageCount,
    int OcrPages,
    int SkippedPages,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<BrdImage> Images)
{
    public BrdReadResult(
        IReadOnlyList<BrdBlock> blocks,
        int pageCount,
        int ocrPages,
        int skippedPages,
        IReadOnlyList<string> warnings)
        : this(blocks, pageCount, ocrPages, skippedPages, warnings, []) { }
}

/// <summary>A user-facing problem with the uploaded file (wrong type, not UTF-8, no text). Becomes a 400.</summary>
public sealed class BrdReadException(string message) : Exception(message);

/// <summary>Shared image filtering, header-dimension parsing and caption heuristics for PDF/DOCX extraction.</summary>
internal static partial class BrdImageHelpers
{
    public const int MinPdfWidth = 140;
    public const int MinPdfHeight = 100;
    public const int MinBytes = 4096;
    public const int RepeatedPageThreshold = 3;

    [GeneratedRegex(@"^(?:(?:Figure|Fig\.?|Diagram|Flowchart|Chart|Screenshot)\b(?:\s*\d+)?[\.\:\-·]?\s+|Screen\b(?:\s*\d+[\.\:\-·]?|\s*[\:\-·])\s+)\S.+", RegexOptions.IgnoreCase)]
    private static partial Regex CaptionPattern();

    public static bool IsExplicitCaption(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        var s = line.Trim();
        return s.Length <= 220 && !s.Contains(" | ", StringComparison.Ordinal) && CaptionPattern().IsMatch(s);
    }

    public static string FallbackCaption(string? section, string? nearbyHint, int page)
    {
        var label = !string.IsNullOrWhiteSpace(section) ? section.Trim()
            : !string.IsNullOrWhiteSpace(nearbyHint) ? nearbyHint.Trim()
            : "Document figure";
        if (label.Length > 420) label = label[..420].TrimEnd();
        return $"{label} (p. {page})";
    }

    public static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static bool LooksLikeJpeg(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;

    public static bool LooksLikePng(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
                          && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A;

    /// <summary>Reads pixel width/height from PNG IHDR or JPEG SOF markers without external imaging dependencies.</summary>
    public static (int Width, int Height) ReadDimensions(byte[] bytes, string contentType)
    {
        if (contentType == "image/png" && bytes.Length >= 24 && LooksLikePng(bytes))
        {
            var w = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
            var h = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
            if (w > 0 && h > 0) return (w, h);
        }
        else if (contentType == "image/jpeg" && bytes.Length >= 4 && LooksLikeJpeg(bytes))
        {
            var i = 2;
            while (i + 3 < bytes.Length)
            {
                while (i < bytes.Length && bytes[i] == 0xFF) i++;
                if (i >= bytes.Length) break;
                var marker = bytes[i++];
                if (marker is 0xD8 or 0xD9 or 0x01 || marker is >= 0xD0 and <= 0xD7) continue;
                if (i + 1 >= bytes.Length) break;
                var segLen = (bytes[i] << 8) | bytes[i + 1];
                if (segLen < 2 || i + segLen > bytes.Length) break;
                var isSof = marker is (>= 0xC0 and <= 0xCF) and not (0xC4 or 0xC8 or 0xCC);
                if (isSof && segLen >= 7)
                {
                    var h = (bytes[i + 3] << 8) | bytes[i + 4];
                    var w = (bytes[i + 5] << 8) | bytes[i + 6];
                    if (w > 0 && h > 0) return (w, h);
                }
                i += segLen;
            }
        }
        return (0, 0);
    }
}
