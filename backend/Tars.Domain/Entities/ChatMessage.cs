namespace Tars.Domain.Entities;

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
