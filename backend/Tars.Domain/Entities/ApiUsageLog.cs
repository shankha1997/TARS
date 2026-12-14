namespace Tars.Domain.Entities;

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
