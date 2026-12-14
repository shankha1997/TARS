using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tars.Application.Common;
using Tars.Application.DTOs.Documents;
using Tars.Application.DTOs.Vector;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Domain.Common;
using Tars.Domain.Entities;
using Tars.Domain.Exceptions;

namespace Tars.Application.Services;

public sealed class RagDocumentService(
    IModuleRepository modules,
    IDocumentFileRepository files,
    IGeminiClientService gemini,
    IBrdDocumentReader reader,
    IQdrantVectorService qdrant,
    IProjectSearchMetaCache searchMeta,
    IOptions<KnowledgeOptions> knowledge,
    ILogger<RagDocumentService> log) : IRagDocumentService
{
    public static string[] AllowedExtensions => DocumentHelper.AllowedExtensions;

    public async Task<BrdUploadResultDto> IndexAsync(int moduleId, string fileName, byte[] data, CancellationToken ct = default)
    {
        var mod = await modules.GetAsync(moduleId) ?? throw new InvalidOperationException($"Module {moduleId} was not found.");
        var read = await reader.ReadAsync(fileName, data, ct, mod.ProjectId);
        var chunks = reader.Chunk(read.Blocks, images: read.Images);
        if (chunks.Count == 0)
            throw new BrdReadException(read.SkippedPages > 0
                ? $"No text could be read: all {read.SkippedPages} page(s) need OCR and it was unavailable. {string.Join(" ", read.Warnings)}"
                : "No extractable text was found in the document.");

        var section = (BrdChunk c) => c.Section is { Length: > 255 } s ? s[..255] : c.Section;
        var docChunks = (await modules.GetChunksAsync(moduleId))
            .Where(k => string.Equals(k.DocumentName, fileName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var oldDocNames = docChunks
            .Select(k => k.DocumentName)
            .Where(n => !string.IsNullOrWhiteSpace(n) && !string.Equals(n, fileName, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var known = new Dictionary<(string? SectionTitle, string ChunkText), float[]>();
        if (await qdrant.IsConfiguredAsync(ct) && docChunks.Count > 0)
        {
            var vectorsById = new Dictionary<int, float[]>();
            try
            {
                foreach (var name in docChunks.Select(k => k.DocumentName!).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.Ordinal))
                    foreach (var kv in await qdrant.GetDocumentGeminiVectorsAsync(moduleId, name, ct))
                        vectorsById[kv.Key] = kv.Value;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                log.LogWarning("Could not read existing Qdrant vectors for '{File}' (module {Module}); re-embedding chunks ({Msg}).", fileName, moduleId, ex.Message);
            }

            foreach (var k in docChunks)
                if (vectorsById.TryGetValue(k.ChunkId, out var vec) && IsGeminiVector(vec))
                    known.TryAdd((k.SectionTitle, k.ChunkText), vec);
        }

        var reused = chunks.Select(c => known.TryGetValue((section(c), c.Text), out var found) ? found : null).ToList();
        var missing = chunks.Where((c, i) => reused[i] is null).ToList();
        List<float[]> fresh = [];
        var mode = "gemini";
        if (missing.Count > 0) (fresh, mode) = await gemini.EmbedDocumentsAsync(missing.Select(c => Embeddable(c.Section, c.Text)).ToList(), ct, mod.ProjectId);
        if (missing.Count < chunks.Count)
            log.LogInformation("Indexing '{File}': reused {Reused} unchanged chunk vectors from Qdrant, embedded {New}", fileName, chunks.Count - missing.Count, missing.Count);

        var next = 0;
        var resolvedVectors = new float[chunks.Count][];
        for (var i = 0; i < chunks.Count; i++)
            resolvedVectors[i] = reused[i] ?? fresh[next++];

        var extractedImages = read.Images.Select(img =>
        {
            var sec = img.Section is { Length: > 255 } s ? s[..255] : img.Section;
            return new ExtractedDocImage(
                img.Page,
                img.OrderOnPage,
                sec,
                IQdrantVectorService.SectionFamilyOf(sec),
                img.Caption,
                img.ContentType,
                img.Width,
                img.Height,
                img.Sha256,
                img.Bytes);
        }).ToList();

        var (inserted, savedImages) = await modules.ReplaceDocumentWithImagesAsync(
            moduleId,
            fileName,
            read.PageCount,
            read.OcrPages,
            extractedImages,
            imgs => chunks.Select((c, i) =>
            {
                var ids = c.ImageIndexes
                    .Where(idx => idx >= 0 && idx < imgs.Count)
                    .Select(idx => imgs[idx].ImageId)
                    .Distinct()
                    .ToList();
                return new ModuleDocChunk
                {
                    ModuleId = moduleId,
                    ChunkIndex = i,
                    SectionTitle = section(c),
                    ChunkText = c.Text,
                    StartPage = c.StartPage,
                    EndPage = c.EndPage,
                    DocumentName = fileName,
                    ImageIdsJson = ids.Count > 0 ? JsonSerializer.Serialize(ids) : null
                };
            }).ToList());

        await files.SaveAsync(moduleId, fileName, DocumentHelper.ContentTypeFor(fileName), data);
        searchMeta.InvalidateModule(moduleId, mod.ProjectId);

        if (await qdrant.IsConfiguredAsync(ct))
        {
            var points = inserted.Select((r, i) =>
            {
                var vec = resolvedVectors[i];
                var geminiVec = IsGeminiVector(vec) ? vec : null;
                var mockVec = VectorMath.MockEmbed(Embeddable(r.SectionTitle, r.ChunkText));
                return new QdrantChunkPoint(
                    Id: (ulong)r.ChunkId,
                    MockVector: mockVec,
                    GeminiVector: geminiVec,
                    ProjectId: mod.ProjectId,
                    ModuleId: moduleId,
                    ModuleName: mod.ModuleName,
                    DocumentName: fileName,
                    SectionTitle: r.SectionTitle ?? "",
                    SectionFamily: IQdrantVectorService.SectionFamilyOf(r.SectionTitle),
                    ChunkIndex: r.ChunkIndex,
                    StartPage: r.StartPage,
                    EndPage: r.EndPage,
                    HasGemini: geminiVec is not null,
                    ImageIds: DocumentHelper.ParseImageIds(r.ImageIdsJson));
            }).ToList();

            try
            {
                await qdrant.EnsureCollectionIfNeededAsync(ct);
                await qdrant.DeleteByDocumentAsync(moduleId, fileName, ct);
                foreach (var oldName in oldDocNames)
                    await qdrant.DeleteByDocumentAsync(moduleId, oldName!, ct);
                await qdrant.UpsertPointsAsync(points, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                log.LogWarning("Qdrant sync after indexing '{File}' for module {Module} failed ({Msg}); SQL text is saved.", fileName, moduleId, ex.Message);
            }
        }

        log.LogInformation("Indexed '{File}' for module {Module}: {Pages} pages ({Ocr} OCR, {Skipped} skipped), {Count} chunks ({Images} images, {Mode} embeddings)",
            fileName, moduleId, read.PageCount, read.OcrPages, read.SkippedPages, inserted.Count, savedImages.Count, mode);
        return new BrdUploadResultDto(moduleId, fileName, inserted.Count, mode, DateTime.UtcNow, read.PageCount, read.OcrPages, read.SkippedPages, read.Warnings, savedImages.Count);
    }

    public async Task<List<string>> RetrieveAsync(int moduleId, string query, int topK = 5, CancellationToken ct = default)
    {
        if (await qdrant.IsConfiguredAsync(ct))
        {
            try
            {
                return await RetrieveViaQdrantAsync(moduleId, query, topK, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                log.LogWarning("Qdrant retrieval for module {Module} failed ({Msg}); falling back to SQL lexical search.", moduleId, ex.Message);
            }
        }
        return await RetrieveFromSqlAsync(moduleId, query, topK);
    }

    private async Task<List<string>> RetrieveViaQdrantAsync(int moduleId, string query, int topK, CancellationToken ct)
    {
        var vocabEntry = await searchMeta.GetModuleVocabularyAsync(moduleId, ct);
        if (!vocabEntry.HasChunks) return [];

        var text = TextNormalizer.Normalize(query);
        var search = QuerySpelling.Correct(text, vocabEntry.Vocabulary);
        if (search != text) log.LogInformation("BRD retrieval for module {Module}: searching the spelling-corrected text", moduleId);

        var geminiDims = gemini.EmbeddingDimensions;
        var mockDims = VectorMath.MockDimensions;
        var scoresById = new Dictionary<int, double>();

        if (!await gemini.IsMockAsync(ct))
        {
            var q = await gemini.EmbedQueryAsync(search, geminiDims, ct);
            if (q.Length == geminiDims)
            {
                var mockVec = VectorMath.MockEmbed(search);
                var geminiTask = qdrant.QueryAsync(q, "gemini", projectId: null, moduleId: moduleId, limit: topK, hasGemini: true, ct);
                var mockOnlyTask = qdrant.QueryAsync(mockVec, "mock", projectId: null, moduleId: moduleId, limit: topK, hasGemini: false, ct);
                await Task.WhenAll(geminiTask, mockOnlyTask);

                foreach (var h in geminiTask.Result)
                    scoresById[h.ChunkId] = Scaled(h.Score, geminiDims);
                foreach (var h in mockOnlyTask.Result)
                {
                    var s = Scaled(h.Score, mockDims);
                    if (!scoresById.TryGetValue(h.ChunkId, out var cur) || s > cur) scoresById[h.ChunkId] = s;
                }

                if (scoresById.Count == 0)
                {
                    foreach (var h in await qdrant.QueryAsync(mockVec, "mock", projectId: null, moduleId: moduleId, limit: topK, ct))
                        scoresById[h.ChunkId] = Scaled(h.Score, mockDims);
                }
            }
            else
            {
                log.LogWarning("BRD retrieval for module {Module}: no {Dims}-d query embedding; searching Qdrant mock space", moduleId, geminiDims);
                var mockVec = q.Length == mockDims ? q : VectorMath.MockEmbed(search);
                foreach (var h in await qdrant.QueryAsync(mockVec, "mock", projectId: null, moduleId: moduleId, limit: topK, ct))
                    scoresById[h.ChunkId] = Scaled(h.Score, mockDims);
            }
        }
        else
        {
            var mockVec = VectorMath.MockEmbed(search);
            foreach (var h in await qdrant.QueryAsync(mockVec, "mock", projectId: null, moduleId: moduleId, limit: topK, ct))
                scoresById[h.ChunkId] = Scaled(h.Score, mockDims);
        }

        if (scoresById.Count == 0)
            throw new InvalidOperationException($"Qdrant returned 0 points for module {moduleId} while SQL has chunks.");

        var winnerIds = scoresById.OrderByDescending(kv => kv.Value).Take(topK).Select(kv => kv.Key).ToList();
        var byId = (await modules.GetChunksByIdsAsync(winnerIds)).ToDictionary(c => c.ChunkId);
        if (byId.Count == 0)
            throw new InvalidOperationException($"Qdrant returned ChunkIds that no longer exist in SQL for module {moduleId}.");

        return winnerIds.Where(byId.ContainsKey).Select(id => Citation(byId[id])).ToList();
    }

    private async Task<List<string>> RetrieveFromSqlAsync(int moduleId, string query, int topK)
    {
        var chunks = await modules.GetChunksAsync(moduleId);
        if (chunks.Count == 0) return [];

        var text = TextNormalizer.Normalize(query);
        var search = QuerySpelling.Correct(text, QuerySpelling.Vocabulary(chunks.SelectMany(c => new[] { c.SectionTitle, c.ChunkText })));
        if (search != text) log.LogInformation("BRD retrieval for module {Module}: searching the spelling-corrected text", moduleId);

        var qMock = VectorMath.MockEmbed(search);
        var mockDims = VectorMath.MockDimensions;
        return chunks
            .Select(c => (Chunk: c, Score: Scaled(VectorMath.Cosine(qMock, VectorMath.MockEmbed(Embeddable(c.SectionTitle, c.ChunkText))), mockDims)))
            .OrderByDescending(x => x.Score)
            .Take(topK)
            .Select(x => Citation(x.Chunk))
            .ToList();
    }

    private bool IsGeminiVector(float[]? vector) =>
        vector is { Length: > 0 } && vector.Length == gemini.EmbeddingDimensions && vector.Length != VectorMath.MockDimensions;

    private double Scaled(double cosine, int dims)
    {
        var gate = dims == VectorMath.MockDimensions ? knowledge.Value.MinScoreMock : knowledge.Value.MinScore;
        return (cosine - gate) / Math.Max(0.05, 1 - gate);
    }

    public static string Embeddable(string? section, string text) => string.IsNullOrWhiteSpace(section) ? text : $"[{section}]\n{text}";

    private static string Citation(ModuleDocChunk c) => Citation(c.DocumentName, c.SectionTitle, c.StartPage, c.EndPage, c.ChunkText);
    private static string Citation(ProjectChunk c) => Citation(c.DocumentName, c.SectionTitle, c.StartPage, c.EndPage, c.ChunkText);

    private static string Citation(string? documentName, string? sectionTitle, int? startPage, int? endPage, string chunkText)
    {
        var pages = startPage is null ? null : startPage == endPage || endPage is null ? $"p. {startPage}" : $"p. {startPage}–{endPage}";
        var label = string.Join(" · ", new[] { DocumentTitle(documentName), sectionTitle, pages }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return label.Length == 0 ? chunkText : $"[{label}]\n{chunkText}";
    }

    public static string? DocumentTitle(string? fileName) => string.IsNullOrWhiteSpace(fileName) ? null : fileName.Trim();
}
