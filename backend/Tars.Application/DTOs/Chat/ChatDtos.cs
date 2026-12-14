using System.ComponentModel.DataAnnotations;

namespace Tars.Application.DTOs.Chat;

public sealed class KnowledgeTurnDto
{
    [Required, RegularExpression("^(user|assistant)$")] public string Role { get; set; } = "user";
    [Required, StringLength(4000)] public string Text { get; set; } = "";
    [StringLength(200)] public string? ModuleName { get; set; }
    public List<string>? Documents { get; set; }
    public bool OutOfScope { get; set; }
}

public sealed class ChatRequestDto
{
    [Required, StringLength(2000, MinimumLength = 2)] public string Question { get; set; } = "";
    public Guid? SessionId { get; set; }
    public int? ModuleId { get; set; }
    [StringLength(255)] public string? DocumentName { get; set; }
    [StringLength(100)] public string? ModelOverride { get; set; }
    [StringLength(40)] public string? AnalysisMode { get; set; }
    public bool? IncludeImages { get; set; }
    public List<KnowledgeTurnDto>? History { get; set; }
}

public sealed record ChatSourceDto(
    string? DocumentName,
    string ModuleName,
    string? SectionTitle,
    int? StartPage,
    int? EndPage,
    double Score);

public sealed record ChatImageDto(
    int ImageId,
    string Url,
    string Caption,
    string DocumentName,
    int PageNumber,
    string? SectionTitle = null,
    int? StepNumber = null);

public sealed record ChatDocumentDto(
    string FileName,
    string Url,
    string ModuleName,
    string ContentType,
    long SizeBytes,
    DateTime ExpiresAt);

public sealed record ChatUsageDto(int PromptTokens, int OutputTokens, int TotalTokens);

public sealed record ChatResponseDto(
    Guid SessionId,
    long MessageId,
    bool InScope,
    string Reason,
    string Answer,
    IReadOnlyList<string> Steps,
    IReadOnlyList<ChatImageDto> Images,
    IReadOnlyList<ChatSourceDto> Sources,
    IReadOnlyList<ChatDocumentDto> Documents,
    string ModelUsed,
    string AnalysisMode,
    ChatUsageDto Usage,
    int LatencyMs,
    double? TopScore = null,
    string? Intent = null,
    IReadOnlyList<KnowledgeCandidateDto>? Candidates = null);

public sealed record KnowledgeCandidateDto(string DocumentName, string ModuleName);

public sealed record ProjectHealthDto(
    int ProjectId,
    string ProjectCode,
    string ProjectName,
    bool IsActive,
    int TotalDocuments,
    int TotalChunks,
    int TotalImages,
    string ActiveModel,
    string ActiveAnalysisMode,
    string VectorProvider,
    bool VectorEnabled,
    bool VectorConnected,
    long VectorPointCount);

public sealed record ChatStreamEvent(string Type, object Data)
{
    public static ChatStreamEvent Status(string phase) => new("status", new { phase });
    public static ChatStreamEvent Delta(string text) => new("delta", new { text });
    public static ChatStreamEvent Step(int index, string text) => new("step", new { index, text });
    public static ChatStreamEvent Images(IReadOnlyList<ChatImageDto> images) => new("images", new { images });
    public static ChatStreamEvent Sources(IReadOnlyList<ChatSourceDto> sources) => new("sources", new { sources });
    public static ChatStreamEvent Reset() => new("reset", new { });
}

public sealed class ChatSessionSummaryDto
{
    public Guid SessionId { get; set; }
    public int ProjectId { get; set; }
    public string ProjectCode { get; set; } = "";
    public string ProjectName { get; set; } = "";
    public int? ModuleId { get; set; }
    public string? ModuleName { get; set; }
    public string Title { get; set; } = "";
    public string Source { get; set; } = "Playground";
    public string ModelUsed { get; set; } = "";
    public string AnalysisMode { get; set; } = "";
    public int MessageCount { get; set; }
    public int TotalTokens { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed record ChatSessionPageDto(IReadOnlyList<ChatSessionSummaryDto> Items, int TotalCount, int Page, int PageSize);

public sealed class ChatMessageDto
{
    public long MessageId { get; set; }
    public Guid SessionId { get; set; }
    public string Role { get; set; } = "user";
    public string Content { get; set; } = "";
    public IReadOnlyList<string> Steps { get; set; } = [];
    public IReadOnlyList<ChatImageDto> Images { get; set; } = [];
    public IReadOnlyList<ChatSourceDto> Sources { get; set; } = [];
    public IReadOnlyList<ChatDocumentDto> Documents { get; set; } = [];
    public bool? InScope { get; set; }
    public string? Reason { get; set; }
    public double? TopScore { get; set; }
    public string? ModelUsed { get; set; }
    public string? AnalysisMode { get; set; }
    public ChatUsageDto? Usage { get; set; }
    public int? LatencyMs { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed record ChatSessionDetailDto(ChatSessionSummaryDto Session, IReadOnlyList<ChatMessageDto> Messages);

public sealed class ChatSessionRenameDto
{
    [Required, StringLength(250, MinimumLength = 1)] public string Title { get; set; } = "";
}

public sealed record StoredChatImageRef(
    int ImageId,
    int ModuleId,
    string Caption,
    string DocumentName,
    int PageNumber,
    string? SectionTitle,
    int? StepNumber);

public sealed record StoredChatDocRef(
    int ModuleId,
    string FileName,
    string ModuleName,
    string ContentType,
    long SizeBytes);
