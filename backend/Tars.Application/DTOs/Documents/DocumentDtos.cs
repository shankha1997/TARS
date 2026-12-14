using System.Text.Json.Serialization;

namespace Tars.Application.DTOs.Documents;

public sealed record ChunkDto(
    int ChunkId,
    int ChunkIndex,
    string? SectionTitle,
    string ChunkText,
    int WordCount,
    int? StartPage,
    int? EndPage,
    string? DocumentName,
    int ImageCount = 0);

public sealed record ModuleImageDto(
    int ImageId,
    string DocumentName,
    int PageNumber,
    int FigureOrder,
    string? SectionTitle,
    string? Caption,
    int Width,
    int Height,
    string Url);

public sealed class ModuleDocumentDto
{
    [JsonIgnore] public int ModuleId { get; set; }
    public string? FileName { get; set; }
    public int ChunkCount { get; set; }
    public int ImageCount { get; set; }
    public int? PageCount { get; set; }
    public int? OcrPages { get; set; }
    public string? EmbeddingMode { get; set; }
    public DateTime? UploadedAt { get; set; }
    public bool HasFile { get; set; }
}

public sealed record BrdUploadResultDto(
    int ModuleId,
    string FileName,
    int ChunkCount,
    string EmbeddingMode,
    DateTime UploadedAt,
    int PageCount,
    int OcrPages,
    int SkippedPages,
    IReadOnlyList<string> Warnings,
    int ImagesExtracted = 0);

public sealed record BatchUploadErrorDto(string FileName, string Error);

public sealed record BatchBrdUploadResultDto(
    int TotalFiles,
    int UploadedCount,
    int FailedCount,
    int TotalChunks,
    int TotalImages,
    IReadOnlyList<BrdUploadResultDto> Results,
    IReadOnlyList<BatchUploadErrorDto> Errors);

public sealed record ReindexDocumentsResultDto(
    int ReindexedDocuments,
    int TotalChunks,
    int TotalImages,
    IReadOnlyList<string> Warnings);

public sealed class BrdUploadLogDto
{
    public int UploadId { get; set; }
    public int ModuleId { get; set; }
    public string ModuleName { get; set; } = "";
    public string FileName { get; set; } = "";
    public long? FileSizeBytes { get; set; }
    public string Status { get; set; } = "";
    public string? Error { get; set; }
    public int? PageCount { get; set; }
    public int? OcrPages { get; set; }
    public int? SkippedPages { get; set; }
    public int? ChunkCount { get; set; }
    public string? EmbeddingMode { get; set; }
    [JsonIgnore] public string? WarningsJson { get; set; }
    public List<string> Warnings { get; set; } = new();
    public DateTime UploadedAt { get; set; }
    public bool IsCurrent { get; set; }
    public bool IsReplaced { get; set; }
}

public sealed class ProjectChunk
{
    public int ChunkId { get; set; }
    public int ModuleId { get; set; }
    public string ModuleName { get; set; } = "";
    public int ChunkIndex { get; set; }
    public string? SectionTitle { get; set; }
    public string ChunkText { get; set; } = "";
    public int? StartPage { get; set; }
    public int? EndPage { get; set; }
    public string? DocumentName { get; set; }
    public string? ImageIdsJson { get; set; }
}

public sealed class ProjectSearchMetaRow
{
    public int ModuleId { get; set; }
    public string ModuleName { get; set; } = "";
    public string? DocumentName { get; set; }
    public string? SectionTitle { get; set; }
    public string ChunkText { get; set; } = "";
}

public sealed class ModuleVocabRow
{
    public string? SectionTitle { get; set; }
    public string ChunkText { get; set; } = "";
}

public sealed class BackfillChunkRow
{
    public int ChunkId { get; set; }
    public int ModuleId { get; set; }
    public int ProjectId { get; set; }
    public string ModuleName { get; set; } = "";
    public int ChunkIndex { get; set; }
    public string? SectionTitle { get; set; }
    public string ChunkText { get; set; } = "";
    public int? StartPage { get; set; }
    public int? EndPage { get; set; }
    public string? DocumentName { get; set; }
    public string? ImageIdsJson { get; set; }
}
