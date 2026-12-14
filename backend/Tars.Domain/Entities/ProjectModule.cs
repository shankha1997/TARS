namespace Tars.Domain.Entities;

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
}
