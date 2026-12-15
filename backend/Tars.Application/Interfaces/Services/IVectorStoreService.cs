using Tars.Application.DTOs.Vector;

namespace Tars.Application.Interfaces.Services;

public interface IVectorStoreService
{
    bool IsEnabled { get; }
    bool IsConfigured { get; }
    string EndpointHost { get; }

    Task<bool> IsConfiguredAsync(CancellationToken ct = default);
    Task<VectorVerifyResultDto> VerifyConnectivityAsync(CancellationToken ct = default);
    Task<(bool Connected, bool ExtensionEnabled, long RowCount, string? ErrorCategory, string? Message)> GetReadOnlyStatusAsync(CancellationToken ct = default);

    Task UpsertChunkVectorsAsync(IReadOnlyList<VectorChunkPoint> points, CancellationToken ct = default);

    Task<List<VectorScoredPoint>> QueryAsync(
        float[] vector,
        string vectorName,
        int? projectId,
        int? moduleId,
        int limit,
        CancellationToken ct = default);

    Task<List<VectorScoredPoint>> QueryAsync(
        float[] vector,
        string vectorName,
        int? projectId,
        int? moduleId,
        int limit,
        bool? hasGemini,
        CancellationToken ct = default);

    Task<List<VectorScoredPoint>> QueryAsync(
        float[] vector,
        string vectorName,
        int? projectId,
        int? moduleId,
        int limit,
        bool? hasGemini,
        string? documentName,
        CancellationToken ct = default);

    Task<List<VectorScoredPoint>> QueryAsync(
        float[] vector,
        string vectorName,
        int? projectId,
        int? moduleId,
        int limit,
        bool? hasGemini,
        IReadOnlyList<string>? documentNames,
        CancellationToken ct = default);

    Task<long> CountAsync(CancellationToken ct = default);
    Task<Dictionary<int, float[]>> GetDocumentGeminiVectorsAsync(int moduleId, string documentName, CancellationToken ct = default);
    (int HttpStatus, string ErrorCategory, string BlockedStep, string Message) DescribeFailure(Exception ex);

    static string SectionFamilyOf(string? sectionTitle) =>
        string.IsNullOrWhiteSpace(sectionTitle) ? "" : sectionTitle.Split(" › ")[0];
}
