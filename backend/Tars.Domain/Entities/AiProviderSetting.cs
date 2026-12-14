using System.Text.Json.Serialization;

namespace Tars.Domain.Entities;

public sealed class AiProviderSetting
{
    public int SettingId { get; set; }
    public string Provider { get; set; } = "Gemini";
    [JsonIgnore] public string? ApiKeyEnc { get; set; }
    public string? ApiKeyLast4 { get; set; }
    public string DefaultModel { get; set; } = "gemini-3.8-flash";
    public string DefaultAnalysisMode { get; set; } = Catalog.AnalysisModes.Balanced;
    public string EmbeddingModel { get; set; } = "gemini-embedding-001";
    public string QuotaTier { get; set; } = Catalog.QuotaTiers.Free;
    public string? ModelLimitsJson { get; set; }
    public bool IsValidated { get; set; }
    public DateTime? LastValidatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
