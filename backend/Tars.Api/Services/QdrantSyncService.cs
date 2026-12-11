using Tars.Api.Data;
using Tars.Api.Models;

namespace Tars.Api.Services;

/// Backfills or re-syncs SQL Server chunks into Qdrant (generating embeddings via Gemini or local MockEmbed).
public sealed class QdrantSyncService(
    ModuleRepository modules,
    QdrantVectorService qdrant,
    GeminiClientService gemini,
    ILogger<QdrantSyncService> log)
{
    private const int BatchSize = 100;

    public async Task EnsureAndBackfillIfEmptyAsync(CancellationToken ct = default)
    {
        if (!qdrant.IsEnabled) return;
        await qdrant.EnsureCollectionAsync(ct);
        var count = await qdrant.CountAsync(ct);
        if (count > 0)
        {
            log.LogInformation("Qdrant collection ready ({Count} points).", count);
            return;
        }
        var res = await SyncInternalAsync(projectId: null, deleteProjectFirst: false, ct);
        if (res.SyncedChunks > 0)
            log.LogInformation("Qdrant startup backfill indexed {Total} SQL chunk(s) ({Gemini} gemini+mock, {MockOnly} mock-only).",
                res.SyncedChunks, res.GeminiChunks, res.MockOnlyChunks);
        else
            log.LogInformation("Qdrant collection ready (0 SQL chunks to backfill).");
    }

    public Task<QdrantSyncResultDto> SyncAllAsync(CancellationToken ct = default) =>
        SyncInternalAsync(projectId: null, deleteProjectFirst: false, ct);

    public Task<QdrantSyncResultDto> SyncProjectAsync(int projectId, CancellationToken ct = default) =>
        SyncInternalAsync(projectId, deleteProjectFirst: true, ct);

    private async Task<QdrantSyncResultDto> SyncInternalAsync(int? projectId, bool deleteProjectFirst, CancellationToken ct)
    {
        if (!qdrant.IsEnabled)
            return new QdrantSyncResultDto(false, 0, 0, 0, 0);

        await qdrant.EnsureCollectionAsync(ct);
        if (deleteProjectFirst && projectId is int pid)
            await qdrant.DeleteByProjectAsync(pid, ct);

        int synced = 0, geminiCount = 0, mockOnlyCount = 0, afterId = 0;
        var geminiDims = gemini.EmbeddingDimensions;

        while (true)
        {
            var batch = await modules.GetAllChunksForBackfillAsync(BatchSize, afterId, projectId);
            if (batch.Count == 0) break;

            var embedTexts = batch.Select(r => RagDocumentService.Embeddable(r.SectionTitle, r.ChunkText)).ToList();
            var (vecs, mode) = await gemini.EmbedDocumentsAsync(embedTexts, ct);
            var useGemini = mode == "gemini" && vecs.Count == batch.Count;

            var points = new List<QdrantChunkPoint>(batch.Count);
            for (var i = 0; i < batch.Count; i++)
            {
                var row = batch[i];
                afterId = row.ChunkId;
                var mockVec = GeminiClientService.MockEmbed(embedTexts[i]);
                var geminiVec = useGemini && vecs[i].Length == geminiDims && vecs[i].Length != GeminiClientService.MockDimensions
                    ? vecs[i]
                    : null;

                points.Add(new QdrantChunkPoint(
                    Id: (ulong)row.ChunkId,
                    MockVector: mockVec,
                    GeminiVector: geminiVec,
                    ProjectId: row.ProjectId,
                    ModuleId: row.ModuleId,
                    ModuleName: row.ModuleName,
                    DocumentName: row.DocumentName ?? "",
                    SectionTitle: row.SectionTitle ?? "",
                    SectionFamily: QdrantVectorService.SectionFamilyOf(row.SectionTitle),
                    ChunkIndex: row.ChunkIndex,
                    StartPage: row.StartPage,
                    EndPage: row.EndPage,
                    HasGemini: geminiVec is not null,
                    ImageIds: DocumentImageRepository.ParseIds(row.ImageIdsJson)));

                synced++;
                if (geminiVec is not null) geminiCount++;
                else mockOnlyCount++;
            }
            await qdrant.UpsertPointsAsync(points, ct);
        }

        var total = await qdrant.CountAsync(ct);
        log.LogInformation("Qdrant sync finished ({Scope}): {Synced} chunk(s) upserted ({Gemini} gemini+mock, {MockOnly} mock-only), {Total} total point(s).",
            projectId is int id ? $"project {id}" : "all projects", synced, geminiCount, mockOnlyCount, total);
        return new QdrantSyncResultDto(true, synced, geminiCount, mockOnlyCount, total);
    }
}
