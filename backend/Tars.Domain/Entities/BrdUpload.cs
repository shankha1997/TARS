namespace Tars.Domain.Entities;

public sealed class BrdUpload
{
    public int UploadId { get; set; }
    public int ModuleId { get; set; }
    public string FileName { get; set; } = "";
    public long? FileSizeBytes { get; set; }
    public string Status { get; set; } = "";
    public string? Error { get; set; }
    public int? PageCount { get; set; }
    public int? OcrPages { get; set; }
    public int? SkippedPages { get; set; }
    public int? ChunkCount { get; set; }
    public string? EmbeddingMode { get; set; }
    public string? WarningsJson { get; set; }
    public DateTime UploadedAt { get; set; }
}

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
