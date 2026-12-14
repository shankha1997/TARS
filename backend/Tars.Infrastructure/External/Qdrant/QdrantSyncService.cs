using Microsoft.Extensions.Logging;
using Tars.Application.Common;
using Tars.Application.DTOs.Vector;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;
using Tars.Application.Services;
using Tars.Domain.Common;

namespace Tars.Infrastructure.External.Qdrant;

public sealed class QdrantSyncService(
    IModuleRepository modules,
    IQdrantVectorService qdrant,
    IGeminiClientService gemini,
    ILogger<QdrantSyncService> log) : IQdrantSyncService
{
    private const int BatchSize = 100;

    public Task<VectorSyncResultDto> SyncAllAsync(CancellationToken ct = default) =>
        SyncInternalAsync(projectId: null, deleteProjectFirst: false, ct);

    public Task<VectorSyncResultDto> SyncProjectAsync(int projectId, CancellationToken ct = default) =>
        SyncInternalAsync(projectId, deleteProjectFirst: true, ct);

    private async Task<VectorSyncResultDto> SyncInternalAsync(int? projectId, bool deleteProjectFirst, CancellationToken ct)
    {
        if (!await qdrant.IsConfiguredAsync(ct))
            return new VectorSyncResultDto(false, 0, 0, 0, 0);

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
            var (vecs, mode) = await gemini.EmbedDocumentsAsync(embedTexts, ct, projectId ?? batch[0].ProjectId);
            var useGemini = mode == "gemini" && vecs.Count == batch.Count;

            var points = new List<QdrantChunkPoint>(batch.Count);
            for (var i = 0; i < batch.Count; i++)
            {
                var row = batch[i];
                afterId = row.ChunkId;
                var mockVec = VectorMath.MockEmbed(embedTexts[i]);
                var geminiVec = useGemini && vecs[i].Length == geminiDims && vecs[i].Length != VectorMath.MockDimensions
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
                    SectionFamily: IQdrantVectorService.SectionFamilyOf(row.SectionTitle),
                    ChunkIndex: row.ChunkIndex,
                    StartPage: row.StartPage,
                    EndPage: row.EndPage,
                    HasGemini: geminiVec is not null,
                    ImageIds: DocumentHelper.ParseImageIds(row.ImageIdsJson)));

                synced++;
                if (geminiVec is not null) geminiCount++;
                else mockOnlyCount++;
            }
            await qdrant.UpsertPointsAsync(points, ct);
        }

        var total = await qdrant.CountAsync(ct);
        log.LogInformation("Qdrant sync finished ({Scope}): {Synced} chunk(s) upserted ({Gemini} gemini+mock, {MockOnly} mock-only), {Total} total point(s).",
            projectId is int id ? $"project {id}" : "all projects", synced, geminiCount, mockOnlyCount, total);
        return new VectorSyncResultDto(true, synced, geminiCount, mockOnlyCount, total);
    }
}
