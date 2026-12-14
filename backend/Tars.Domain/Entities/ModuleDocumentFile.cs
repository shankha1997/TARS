namespace Tars.Domain.Entities;

public sealed class ModuleDocumentFile
{
    public int FileId { get; set; }
    public int ModuleId { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public byte[] Content { get; set; } = [];
    public DateTime UploadedAt { get; set; }
}

public sealed record StoredDocumentFile(
    int ModuleId,
    string FileName,
    string ContentType,
    long SizeBytes,
    string Sha256,
    byte[] Content);
