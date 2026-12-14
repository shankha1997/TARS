using System.Text.Json.Serialization;

namespace Tars.Domain.Entities;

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
    public string DefaultAnalysisMode { get; set; } = Catalog.AnalysisModes.Balanced;
    public double StrictnessThreshold { get; set; } = 0.55;
    public bool IncludeVisualExamples { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
