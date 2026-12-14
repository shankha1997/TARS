using Tars.Domain.Common;
using Tars.Domain.Entities;
using Tars.Domain.Exceptions;

namespace Tars.Infrastructure.DocumentProcessing.Brd;

public enum BrdFileKind { Pdf, Docx, Markdown, Text }

/// <summary>Extension → kind, and the magic-byte check from Reader's DocumentKinds.HasValidSignature.</summary>
public static class BrdFileType
{
    public static readonly string[] AllowedExtensions = [".pdf", ".docx", ".md", ".txt"];

    public static BrdFileKind FromFileName(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".pdf" => BrdFileKind.Pdf,
        ".docx" => BrdFileKind.Docx,
        ".md" => BrdFileKind.Markdown,
        ".txt" => BrdFileKind.Text,
        _ => throw new BrdReadException("Only .pdf, .docx, .md and .txt files are supported.")
    };

    /// <summary>The file's first bytes must match its extension, so a renamed binary never reaches a parser.</summary>
    public static void EnsureSignature(BrdFileKind kind, ReadOnlySpan<byte> data)
    {
        var header = data[..Math.Min(data.Length, 1024)];
        var ok = kind switch
        {
            BrdFileKind.Pdf => header.IndexOf("%PDF-"u8) >= 0,                 // junk before %PDF- is allowed within 1 KB
            BrdFileKind.Docx => header.StartsWith("PK\x03\x04"u8),             // DOCX is a ZIP archive
            _ => IsUtf16Bom(header) || header.IndexOf((byte)0) < 0             // UTF-8 text never contains NUL
        };
        if (!ok)
            throw new BrdReadException(kind switch
            {
                BrdFileKind.Pdf => "This file is not a real PDF (its contents don't match the .pdf extension).",
                BrdFileKind.Docx => "This file is not a real Word .docx document. Old .doc files must be saved as .docx first.",
                _ => "This file looks binary, not text. Upload a .txt or .md saved as UTF-8."
            });
    }

    public static bool IsUtf16Bom(ReadOnlySpan<byte> b) => b.Length >= 2 && ((b[0] == 0xFF && b[1] == 0xFE) || (b[0] == 0xFE && b[1] == 0xFF));
}
