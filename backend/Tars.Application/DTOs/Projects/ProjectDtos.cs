using System.ComponentModel.DataAnnotations;
using Tars.Domain.Catalog;

namespace Tars.Application.DTOs.Projects;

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
