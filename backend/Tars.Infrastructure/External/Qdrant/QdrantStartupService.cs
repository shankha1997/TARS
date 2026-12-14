using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tars.Application.Interfaces.Services;

namespace Tars.Infrastructure.External.Qdrant;

/// <summary>
/// Runs a strictly read-only Qdrant Cloud connectivity check (`GET /collections`) at startup.
/// Never creates collections or mutates data automatically on startup.
/// </summary>
public sealed class QdrantStartupService(IQdrantVectorService qdrant, ILogger<QdrantStartupService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        try
        {
            await qdrant.EnsureLoadedAsync(ct);
            if (!qdrant.IsEnabled)
            {
                log.LogInformation("Qdrant vector search disabled; using SQL lexical fallback.");
                return;
            }
            var res = await qdrant.VerifyConnectivityAsync(ct);
            if (res.Connected)
            {
                log.LogInformation("Qdrant Cloud read-only check succeeded: {Count} collection(s), target '{Collection}' present={Exists}.",
                    res.CollectionCount, res.CollectionName, res.CollectionExists);
            }
            else
            {
                log.LogWarning("Qdrant Cloud read-only check incomplete ({Category} at {Step}): {Msg}; SQL lexical fallback active.",
                    res.ErrorCategory, res.BlockedStep, res.Message);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            log.LogWarning("Qdrant Cloud startup probe failed ({Msg}); falling back cleanly to SQL lexical retrieval.", ex.Message);
        }
    }
}
