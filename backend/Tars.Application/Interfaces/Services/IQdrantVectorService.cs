using Tars.Application.DTOs.Vector;

namespace Tars.Application.Interfaces.Services;

public interface IQdrantVectorService
{
    Task EnsureLoadedAsync(CancellationToken ct = default);
    Task<bool> IsConfiguredAsync(CancellationToken ct = default);
    void ResetCollectionEnsured();
    QdrantConnectionSettings CurrentSettings();
    bool IsEnabled { get; }
    bool HasToken { get; }
    bool IsConfigured { get; }

    Task<VectorVerifyResultDto> VerifyConnectivityAsync(CancellationToken ct = default);
    Task<VectorVerifyResultDto> VerifyConnectivityAsync(QdrantConnectionSettings settings, CancellationToken ct = default);
    Task<(bool Connected, bool CollectionExists, long RowCount, string? ErrorCategory, string? Message)> GetReadOnlyStatusAsync(CancellationToken ct = default);

    Task EnsureCollectionIfNeededAsync(CancellationToken ct = default);
    Task EnsureCollectionAsync(CancellationToken ct = default);
    Task UpsertPointsAsync(IReadOnlyList<QdrantChunkPoint> points, CancellationToken ct = default);

    Task<List<QdrantScoredPoint>> QueryAsync(
        float[] vector,
        string vectorName,
        int? projectId,
        int? moduleId,
        int limit,
        CancellationToken ct = default);

    Task<List<QdrantScoredPoint>> QueryAsync(
        float[] vector,
        string vectorName,
        int? projectId,
        int? moduleId,
        int limit,
        bool? hasGemini,
        CancellationToken ct = default);

    Task<List<QdrantScoredPoint>> QueryAsync(
        float[] vector,
        string vectorName,
        int? projectId,
        int? moduleId,
        int limit,
        bool? hasGemini,
        string? documentName,
        CancellationToken ct = default);

    Task<List<QdrantScoredPoint>> QueryAsync(
        float[] vector,
        string vectorName,
        int? projectId,
        int? moduleId,
        int limit,
        bool? hasGemini,
        IReadOnlyList<string>? documentNames,
        CancellationToken ct = default);

    Task DeleteByDocumentAsync(int moduleId, string documentName, CancellationToken ct = default);
    Task DeleteByProjectDocumentAsync(int projectId, string documentName, CancellationToken ct = default);
    Task DeleteByModuleAsync(int moduleId, CancellationToken ct = default);
    Task DeleteByProjectAsync(int projectId, CancellationToken ct = default);
    Task UpdateModuleNameAsync(int moduleId, string newModuleName, CancellationToken ct = default);
    Task<long> CountAsync(CancellationToken ct = default);
    Task<Dictionary<int, float[]>> GetDocumentGeminiVectorsAsync(int moduleId, string documentName, CancellationToken ct = default);
    (int HttpStatus, string ErrorCategory, string BlockedStep, string Message) DescribeFailure(Exception ex);

    static string SectionFamilyOf(string? sectionTitle) =>
        string.IsNullOrWhiteSpace(sectionTitle) ? "" : sectionTitle.Split(" › ")[0];
}
