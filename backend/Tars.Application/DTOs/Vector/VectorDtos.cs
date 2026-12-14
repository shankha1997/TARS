using System.ComponentModel.DataAnnotations;

namespace Tars.Application.DTOs.Vector;

public sealed record VectorVerifyResultDto(
    bool Connected,
    int CollectionCount,
    IReadOnlyList<string> Collections,
    bool CollectionExists,
    string Endpoint,
    string CollectionName,
    string? ErrorCategory = null,
    string? BlockedStep = null,
    string? Message = null);

public sealed record VectorSettingsDto(
    string Provider,
    bool Enabled,
    string Endpoint,
    string CollectionName,
    bool HasToken,
    string? TokenLast4,
    string TokenSource,
    bool IsValidated,
    DateTime? LastValidatedAt);

public sealed class VectorSettingsUpdateDto
{
    [StringLength(500)] public string? Token { get; set; }
    public bool ClearToken { get; set; }
    public bool? Enabled { get; set; }
    [StringLength(300)] public string? Endpoint { get; set; }
    [StringLength(120)] public string? CollectionName { get; set; }
}

public sealed class VectorTokenValidateDto
{
    [StringLength(500)] public string? Token { get; set; }
    [StringLength(300)] public string? Endpoint { get; set; }
    [StringLength(120)] public string? CollectionName { get; set; }
}

public sealed record VectorSyncResultDto(bool Enabled, int SyncedChunks, int GeminiChunks, int MockOnlyChunks, long TotalPoints);

public sealed record QdrantChunkPoint(
    ulong Id,
    float[] MockVector,
    float[]? GeminiVector,
    int ProjectId,
    int ModuleId,
    string ModuleName,
    string DocumentName,
    string SectionTitle,
    string SectionFamily,
    int ChunkIndex,
    int? StartPage,
    int? EndPage,
    bool HasGemini,
    IReadOnlyList<int>? ImageIds = null);

public sealed record QdrantScoredPoint(
    int ChunkId,
    double Score,
    int ProjectId,
    int ModuleId,
    string ModuleName,
    string DocumentName,
    string? SectionTitle,
    string SectionFamily,
    int ChunkIndex,
    int? StartPage,
    int? EndPage,
    bool HasGemini,
    IReadOnlyList<int>? ImageIds = null);

public sealed record QdrantConnectionSettings(
    bool Enabled,
    string Endpoint,
    string Token,
    string CollectionName,
    int TimeoutSeconds)
{
    public bool HasToken => !string.IsNullOrWhiteSpace(Token);
    public bool IsConfigured => Enabled && !string.IsNullOrWhiteSpace(Endpoint) && (HasToken || IsLocalEndpoint(Endpoint));

    private static bool IsLocalEndpoint(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsLoopback;
}

public sealed record QdrantResolvedConfig(
    QdrantConnectionSettings Settings,
    string? TokenLast4,
    string TokenSource,
    bool IsValidated,
    DateTime? LastValidatedAt);
