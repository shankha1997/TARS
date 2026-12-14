namespace Tars.Domain.Entities;

public sealed class ModuleDocImage
{
    public int ImageId { get; set; }
    public int ModuleId { get; set; }
    public string DocumentName { get; set; } = "";
    public int PageNumber { get; set; }
    public int FigureOrder { get; set; }
    public string? SectionTitle { get; set; }
    public string? SectionFamily { get; set; }
    public string? Caption { get; set; }
    public string ContentType { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public string Sha256 { get; set; } = "";
    public byte[] Content { get; set; } = [];
    public DateTime UploadedAt { get; set; }
}

public sealed record ExtractedDocImage(
    int PageNumber,
    int FigureOrder,
    string? SectionTitle,
    string? SectionFamily,
    string? Caption,
    string ContentType,
    int Width,
    int Height,
    string Sha256,
    byte[] Content);

public sealed class DocImageMeta
{
    public int ImageId { get; set; }
    public int ModuleId { get; set; }
    public string DocumentName { get; set; } = "";
    public int PageNumber { get; set; }
    public int FigureOrder { get; set; }
    public string? SectionTitle { get; set; }
    public string? SectionFamily { get; set; }
    public string? Caption { get; set; }
    public string ContentType { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public string Sha256 { get; set; } = "";
}

public sealed class DocImageBinary
{
    public int ImageId { get; set; }
    public int ModuleId { get; set; }
    public string DocumentName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public byte[] Content { get; set; } = [];
}
