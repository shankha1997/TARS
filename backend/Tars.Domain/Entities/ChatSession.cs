namespace Tars.Domain.Entities;

public sealed class ChatSession
{
    public Guid SessionId { get; set; }
    public int ProjectId { get; set; }
    public int? ModuleId { get; set; }
    public string Title { get; set; } = "";
    public string Source { get; set; } = "Playground";
    public string ModelUsed { get; set; } = "gemini-3.8-flash";
    public string AnalysisMode { get; set; } = Catalog.AnalysisModes.Balanced;
    public int MessageCount { get; set; }
    public int TotalTokens { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
