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

public sealed record VectorSyncResultDto(bool Enabled, int SyncedChunks, int GeminiChunks, int MockOnlyChunks, long TotalPoints);

public sealed record VectorChunkPoint(
    int ChunkId,
    float[] MockVector,
    float[]? GeminiVector,
    bool HasGemini);

public sealed record VectorScoredPoint(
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
