using Microsoft.Extensions.Logging;
using Tars.Application.DTOs.Vector;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;
using Tars.Application.Services;
using Tars.Domain.Common;

namespace Tars.Infrastructure.External.Supabase;

public sealed class PgVectorSyncService(
    IModuleRepository modules,
    IVectorStoreService vectorStore,
    IGeminiClientService gemini,
    ILogger<PgVectorSyncService> log) : IVectorSyncService
{
    private const int BatchSize = 100;

    public Task<VectorSyncResultDto> SyncAllAsync(CancellationToken ct = default) =>
        SyncInternalAsync(projectId: null, ct);

    public Task<VectorSyncResultDto> SyncProjectAsync(int projectId, CancellationToken ct = default) =>
        SyncInternalAsync(projectId, ct);

    private async Task<VectorSyncResultDto> SyncInternalAsync(int? projectId, CancellationToken ct)
    {
        if (!await vectorStore.IsConfiguredAsync(ct))
            return new VectorSyncResultDto(false, 0, 0, 0, 0);

        int synced = 0, geminiCount = 0, mockOnlyCount = 0, afterId = 0;
        var geminiDims = gemini.EmbeddingDimensions;

        while (true)
        {
            var batch = await modules.GetAllChunksForBackfillAsync(BatchSize, afterId, projectId);
            if (batch.Count == 0) break;

            var embedTexts = batch.Select(r => RagDocumentService.Embeddable(r.SectionTitle, r.ChunkText)).ToList();
            var (vecs, mode) = await gemini.EmbedDocumentsAsync(embedTexts, ct, projectId ?? batch[0].ProjectId);
            var useGemini = mode == "gemini" && vecs.Count == batch.Count;

            var points = new List<VectorChunkPoint>(batch.Count);
            for (var i = 0; i < batch.Count; i++)
            {
                var row = batch[i];
                afterId = row.ChunkId;
                var mockVec = VectorMath.MockEmbed(embedTexts[i]);
                var geminiVec = useGemini && vecs[i].Length == geminiDims && vecs[i].Length != VectorMath.MockDimensions
                    ? vecs[i]
                    : null;

                points.Add(new VectorChunkPoint(
                    ChunkId: row.ChunkId,
                    MockVector: mockVec,
                    GeminiVector: geminiVec,
                    HasGemini: geminiVec is not null));

                synced++;
                if (geminiVec is not null) geminiCount++;
                else mockOnlyCount++;
            }
            await vectorStore.UpsertChunkVectorsAsync(points, ct);
        }

        var total = await vectorStore.CountAsync(ct);
        log.LogInformation("Supabase pgvector sync finished ({Scope}): {Synced} chunk(s) updated ({Gemini} gemini+mock, {MockOnly} mock-only), {Total} total vector row(s).",
            projectId is int id ? $"project {id}" : "all projects", synced, geminiCount, mockOnlyCount, total);
        return new VectorSyncResultDto(true, synced, geminiCount, mockOnlyCount, total);
    }
}
