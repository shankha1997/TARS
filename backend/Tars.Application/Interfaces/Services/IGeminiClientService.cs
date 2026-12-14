using Tars.Domain.Catalog;

namespace Tars.Application.Interfaces.Services;

public sealed record GuideImageRef(int Image, int? Step, string? Caption);

public sealed record GuideAnswer(
    bool InScope,
    string Answer,
    List<string> Steps,
    List<int> UsedSources,
    string Intent = KnowledgeIntents.Information,
    List<int>? Documents = null,
    List<GuideImageRef>? Images = null,
    string ModelUsed = "",
    int PromptTokens = 0,
    int OutputTokens = 0,
    int TotalTokens = 0);

public sealed record GuidePartial(string? Intent, bool? InScope, string Answer, IReadOnlyList<string> Steps, bool Restart = false);

public interface IGeminiClientService
{
    int EmbeddingDimensions { get; }
    Task<bool> IsMockAsync(CancellationToken ct = default);

    Task<(List<float[]> Vectors, string Mode)> EmbedDocumentsAsync(
        IReadOnlyList<string> texts,
        CancellationToken ct = default,
        int? projectId = null);

    Task<float[]> EmbedQueryAsync(
        string text,
        int storedDimensions,
        CancellationToken ct = default,
        int? projectId = null,
        Guid? sessionId = null);

    Task<List<float[]>> EmbedQueriesAsync(
        IReadOnlyList<string> texts,
        int storedDimensions,
        CancellationToken ct = default,
        int? projectId = null,
        Guid? sessionId = null);

    Task<List<string>> OcrPdfPagesAsync(
        byte[] pdf,
        IReadOnlyList<int> pageNumbers,
        CancellationToken ct = default,
        int? projectId = null);

    Task<GuideAnswer> AnswerFromDocumentsAsync(
        string projectName,
        string question,
        IReadOnlyList<(string Role, string Text)> history,
        IReadOnlyList<string> excerpts,
        string? preferredModel = null,
        string analysisMode = AnalysisModes.Balanced,
        CancellationToken ct = default,
        IReadOnlyList<string>? documents = null,
        Func<GuidePartial, Task>? onPartial = null,
        IReadOnlyList<string>? availableImages = null,
        int? projectId = null,
        Guid? sessionId = null);
}
