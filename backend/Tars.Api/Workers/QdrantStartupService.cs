using Tars.Api.Services;

namespace Tars.Api.Workers;

/// Ensures the Qdrant collection and payload indexes exist at startup and backfills from SQL if empty.
/// Catches and logs errors when Qdrant is temporarily unreachable so the API starts cleanly with SQL fallback.
public sealed class QdrantStartupService(QdrantVectorService qdrant, QdrantSyncService sync, ILogger<QdrantStartupService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        if (!qdrant.IsEnabled)
        {
            log.LogInformation("Qdrant disabled (Qdrant:Enabled=false); using SQL in-memory vector search.");
            return;
        }
        try
        {
            await sync.EnsureAndBackfillIfEmptyAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            log.LogWarning("Qdrant startup initialization/backfill failed ({Msg}); falling back to SQL search until Qdrant is reachable.", ex.Message);
        }
    }
}

