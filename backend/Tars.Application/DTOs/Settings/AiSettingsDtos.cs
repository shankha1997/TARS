using System.ComponentModel.DataAnnotations;
using Tars.Domain.Catalog;

namespace Tars.Application.DTOs.Settings;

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

public sealed record AiRuntimeConfig(
    string ApiKey,
    bool HasApiKey,
    string? ApiKeyLast4,
    bool IsValidated,
    DateTime? LastValidatedAt,
    bool IsMock,
    string DefaultModel,
    string DefaultAnalysisMode,
    string EmbeddingModel,
    string QuotaTier,
    Dictionary<string, ModelTierLimits> CustomLimits);
