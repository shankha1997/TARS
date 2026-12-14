namespace Tars.Domain.Entities;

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
