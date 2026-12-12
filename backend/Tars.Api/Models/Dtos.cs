using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tars.Api.Models;

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}

// ---------------- Projects & Keys ----------------
public sealed class ProjectUpsertDto
{
    [Required, StringLength(80), RegularExpression(@"^[A-Za-z0-9_\-]+$", ErrorMessage = "Project code may contain letters, digits, '-' and '_' only.")]
    public string ProjectCode { get; set; } = "";
    [Required, StringLength(200)] public string ProjectName { get; set; } = "";
    [StringLength(1000)] public string? Description { get; set; }
    [StringLength(100)] public string? DefaultModel { get; set; }
    [StringLength(40)] public string? DefaultAnalysisMode { get; set; }
    [Range(0.25, 0.90)] public double StrictnessThreshold { get; set; } = 0.55;
    public bool IncludeVisualExamples { get; set; } = true;
    public bool IsActive { get; set; } = true;
}

public sealed class ProjectDto
{
    public int ProjectId { get; set; }
    public string ProjectCode { get; set; } = "";
    public string ProjectName { get; set; } = "";
    public string? Description { get; set; }
    public string ProjectApiKeyPrefix { get; set; } = "";
    public string? DefaultModel { get; set; }
    public string DefaultAnalysisMode { get; set; } = AnalysisModes.Balanced;
    public double StrictnessThreshold { get; set; } = 0.55;
    public bool IncludeVisualExamples { get; set; } = true;
    public bool IsActive { get; set; }
    public int DocumentCount { get; set; }
    public int ChunkCount { get; set; }
    public int ImageCount { get; set; }
    public int ChatSessionCount { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed record ProjectCreatedDto(ProjectDto Project, string ApiKey);
public sealed record ProjectApiKeyDto(int ProjectId, string ProjectCode, string ApiKeyPrefix, string ApiKey);

// ---------------- Knowledge Base Documents ----------------
public sealed record ChunkDto(int ChunkId, int ChunkIndex, string? SectionTitle, string ChunkText, int WordCount, int? StartPage, int? EndPage, string? DocumentName, int ImageCount = 0);

public sealed record ModuleImageDto(int ImageId, string DocumentName, int PageNumber, int FigureOrder, string? SectionTitle, string? Caption, int Width, int Height, string Url);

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

public sealed record BrdUploadResultDto(int ModuleId, string FileName, int ChunkCount, string EmbeddingMode, DateTime UploadedAt,
    int PageCount, int OcrPages, int SkippedPages, IReadOnlyList<string> Warnings, int ImagesExtracted = 0);

public sealed record BatchUploadErrorDto(string FileName, string Error);

public sealed record BatchBrdUploadResultDto(
    int TotalFiles,
    int UploadedCount,
    int FailedCount,
    int TotalChunks,
    int TotalImages,
    IReadOnlyList<BrdUploadResultDto> Results,
    IReadOnlyList<BatchUploadErrorDto> Errors);

public sealed record ReindexDocumentsResultDto(int ReindexedDocuments, int TotalChunks, int TotalImages, IReadOnlyList<string> Warnings);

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

// ---------------- AI Settings & Model Catalog ----------------
public sealed record AvailableModelDto(
    string ModelId,
    string DisplayName,
    string RecommendedMode,
    string TierSummary,
    string Description,
    bool IsEmbedding,
    bool DiscoveredLive,
    ModelTierLimits EffectiveLimits);

public sealed record AnalysisModeDto(
    string Mode,
    string Label,
    string DefaultModel,
    int TopK,
    int MaxVisuals,
    string Description);

public sealed record AiSettingsDto(
    string Provider,
    bool HasApiKey,
    string? ApiKeyLast4,
    bool IsValidated,
    DateTime? LastValidatedAt,
    bool IsMock,
    string DefaultModel,
    string DefaultAnalysisMode,
    string EmbeddingModel,
    string QuotaTier,
    Dictionary<string, ModelTierLimits> ModelLimits,
    IReadOnlyList<AvailableModelDto> AvailableModels,
    IReadOnlyList<AnalysisModeDto> AnalysisModes);

public sealed class AiSettingsUpdateDto
{
    [StringLength(300)] public string? ApiKey { get; set; }
    public bool ClearApiKey { get; set; }
    [StringLength(100)] public string? DefaultModel { get; set; }
    [StringLength(40)] public string? DefaultAnalysisMode { get; set; }
    [StringLength(100)] public string? EmbeddingModel { get; set; }
    [StringLength(40)] public string? QuotaTier { get; set; }
    public Dictionary<string, ModelTierLimits>? ModelLimits { get; set; }
}

public sealed class AiKeyValidateDto
{
    [StringLength(300)] public string? ApiKey { get; set; }
}

public sealed record AiKeyValidationResultDto(
    bool Valid,
    string Message,
    string? ApiKeyLast4,
    DateTime CheckedAt,
    IReadOnlyList<string> DiscoveredModels);

// ---------------- Usage & Remaining Quota ----------------
public sealed record ModelQuotaStatusDto(
    string ModelId,
    string DisplayName,
    string AnalysisMode,
    bool IsEmbedding,
    int UsedTodayRequests,
    int LimitRpd,
    int RemainingRpd,
    double RemainingRpdPercent,
    int UsedLastMinuteRequests,
    int LimitRpm,
    int RemainingRpm,
    long UsedTodayTokens,
    long UsedLastMinuteTokens,
    int LimitTpm,
    long RemainingTpm,
    bool IsRateLimited,
    int CooldownSecondsRemaining);

public sealed record DailyUsagePointDto(string Date, int Requests, long Tokens, int Errors, int AvgLatencyMs);
public sealed record ProjectUsageRowDto(int? ProjectId, string ProjectCode, string ProjectName, int Requests, long Tokens, int AvgLatencyMs);

public sealed record UsageSummaryDto(
    string QuotaTier,
    string ActiveModel,
    int TotalRequests,
    long TotalTokens,
    int ErrorCount,
    int AvgLatencyMs,
    IReadOnlyList<ModelQuotaStatusDto> Models,
    IReadOnlyList<DailyUsagePointDto> DailySeries,
    IReadOnlyList<ProjectUsageRowDto> ByProject);

// ---------------- Dashboard & Vector Store ----------------
public sealed record DashboardVectorStatusDto(
    string Provider,
    bool Enabled,
    bool HasToken,
    bool Connected,
    long PointCount,
    string Endpoint,
    string CollectionName,
    bool CollectionExists,
    string? ErrorCategory = null,
    string? StatusMessage = null);

public sealed record VectorVerifyResultDto(
    bool Connected,
    int CollectionCount,
    IReadOnlyList<string> Collections,
    bool CollectionExists,
    string Endpoint,
    string CollectionName,
    string? ErrorCategory = null,
    string? BlockedStep = null,
    string? Message = null);

public sealed record VectorSettingsDto(
    string Provider,
    bool Enabled,
    string Endpoint,
    string CollectionName,
    bool HasToken,
    string? TokenLast4,
    string TokenSource,
    bool IsValidated,
    DateTime? LastValidatedAt);

public sealed class VectorSettingsUpdateDto
{
    [StringLength(500)] public string? Token { get; set; }
    public bool ClearToken { get; set; }
    public bool? Enabled { get; set; }
    [StringLength(300)] public string? Endpoint { get; set; }
    [StringLength(120)] public string? CollectionName { get; set; }
}

public sealed class VectorTokenValidateDto
{
    [StringLength(500)] public string? Token { get; set; }
    [StringLength(300)] public string? Endpoint { get; set; }
    [StringLength(120)] public string? CollectionName { get; set; }
}

public sealed record DashboardAiStatusDto(bool HasApiKey, bool IsValidated, bool IsMock, string DefaultModel, string DefaultAnalysisMode, string QuotaTier);
public sealed record DashboardTodayUsageDto(int Requests, long Tokens, int ActiveModelRemainingRpd, int ActiveModelLimitRpd, double ActiveModelRemainingPercent);

public sealed record DashboardSummaryDto(
    int Projects,
    int ActiveProjects,
    int Documents,
    int Chunks,
    int Images,
    int ChatSessions,
    int ChatMessages,
    DashboardVectorStatusDto VectorStore,
    DashboardAiStatusDto Ai,
    DashboardTodayUsageDto TodayUsage);

// ---------------- Chatbot API & RAG ----------------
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

public static class KnowledgeIntents
{
    public const string HowTo = "how_to", Information = "information", ExecuteAction = "execute_action",
        DocumentRequest = "document_request", ActionStatus = "action_status", Clarify = "clarify";
    public static readonly string[] All = [HowTo, Information, ExecuteAction, DocumentRequest, ActionStatus, Clarify];
}

// ---------------- Chat History ----------------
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

// ---------------- Stored Image Reference (for Chat History persistence & re-signing) ----------------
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

// ---------------- Retrieval Projections ----------------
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

public sealed record VectorSyncResultDto(bool Enabled, int SyncedChunks, int GeminiChunks, int MockOnlyChunks, long TotalPoints);
