using System.Text.Json.Serialization;

namespace Tars.Api.Models;

public sealed class AiProviderSetting
{
    public int SettingId { get; set; }
    public string Provider { get; set; } = "Gemini";
    [JsonIgnore] public string? ApiKeyEnc { get; set; }
    public string? ApiKeyLast4 { get; set; }
    public string DefaultModel { get; set; } = "gemini-3.8-flash";
    public string DefaultAnalysisMode { get; set; } = AnalysisModes.Balanced;
    public string EmbeddingModel { get; set; } = "gemini-embedding-001";
    public string QuotaTier { get; set; } = QuotaTiers.Free;
    public string? ModelLimitsJson { get; set; }
    public bool IsValidated { get; set; }
    public DateTime? LastValidatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class Project
{
    public int ProjectId { get; set; }
    public string ProjectCode { get; set; } = "";
    public string ProjectName { get; set; } = "";
    public string? Description { get; set; }
    [JsonIgnore] public string ProjectApiKeyHash { get; set; } = "";
    public string ProjectApiKeyPrefix { get; set; } = "";
    [JsonIgnore] public string? ProjectApiKeyEnc { get; set; }
    public string? DefaultModel { get; set; }
    public string DefaultAnalysisMode { get; set; } = AnalysisModes.Balanced;
    public double StrictnessThreshold { get; set; } = 0.55;
    public bool IncludeVisualExamples { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class ProjectModule
{
    public int ModuleId { get; set; }
    public int ProjectId { get; set; }
    public string ModuleName { get; set; } = "";
    public string? Description { get; set; }
    public string? Tags { get; set; }
    public string? RoutePattern { get; set; }
    public string? BrdFileName { get; set; }
    public int ChunkCount { get; set; }
    public int? BrdPageCount { get; set; }
    public int? BrdOcrPages { get; set; }
    public DateTime? UploadedAt { get; set; }
    public int ImageCount { get; set; }
    /// Every document indexed for the module (filled by the modules list; not a column).
    public List<ModuleDocumentDto> Documents { get; set; } = new();
}

public sealed class ModuleDocChunk
{
    public int ChunkId { get; set; }
    public int ModuleId { get; set; }
    public int ChunkIndex { get; set; }
    public string? SectionTitle { get; set; }
    public string ChunkText { get; set; } = "";
    public int? StartPage { get; set; }
    public int? EndPage { get; set; }
    public string? DocumentName { get; set; }
    public string? ImageIdsJson { get; set; }
}

public sealed class ChatSession
{
    public Guid SessionId { get; set; }
    public int ProjectId { get; set; }
    public int? ModuleId { get; set; }
    public string Title { get; set; } = "";
    public string Source { get; set; } = "Playground";
    public string ModelUsed { get; set; } = "gemini-3.8-flash";
    public string AnalysisMode { get; set; } = AnalysisModes.Balanced;
    public int MessageCount { get; set; }
    public int TotalTokens { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class ChatMessage
{
    public long MessageId { get; set; }
    public Guid SessionId { get; set; }
    public string Role { get; set; } = "user";
    public string Content { get; set; } = "";
    public string? StepsJson { get; set; }
    public string? ImagesJson { get; set; }
    public string? SourcesJson { get; set; }
    public string? DocumentsJson { get; set; }
    public bool? InScope { get; set; }
    public string? Reason { get; set; }
    public double? TopScore { get; set; }
    public string? ModelUsed { get; set; }
    public string? AnalysisMode { get; set; }
    public int? PromptTokens { get; set; }
    public int? OutputTokens { get; set; }
    public int? TotalTokens { get; set; }
    public int? LatencyMs { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class ApiUsageLog
{
    public long UsageId { get; set; }
    public int? ProjectId { get; set; }
    public Guid? SessionId { get; set; }
    public string Operation { get; set; } = "";
    public string ModelId { get; set; } = "";
    public int PromptTokens { get; set; }
    public int OutputTokens { get; set; }
    public int TotalTokens { get; set; }
    public int LatencyMs { get; set; }
    public bool Succeeded { get; set; } = true;
    public int HttpStatus { get; set; } = 200;
    public string? ErrorCode { get; set; }
    public DateTime CreatedAt { get; set; }
}
