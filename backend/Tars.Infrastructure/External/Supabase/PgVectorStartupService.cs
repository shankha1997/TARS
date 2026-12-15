using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tars.Application.Interfaces.Services;

namespace Tars.Infrastructure.External.Supabase;

/// <summary>
/// Runs a strictly read-only Supabase PostgreSQL + pgvector connectivity check at startup.
/// </summary>
public sealed class PgVectorStartupService(IVectorStoreService vectorStore, ILogger<PgVectorStartupService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        try
        {
            if (!vectorStore.IsEnabled)
            {
                log.LogInformation("Supabase pgvector search disabled; using in-memory lexical fallback.");
                return;
            }
            var res = await vectorStore.VerifyConnectivityAsync(ct);
            if (res.Connected && res.CollectionExists)
            {
                log.LogInformation("Supabase PostgreSQL + pgvector check succeeded on {Host}: {Msg}", res.Endpoint, res.Message);
            }
            else
            {
                log.LogWarning("Supabase pgvector check incomplete ({Category} at {Step}): {Msg}; lexical fallback active.",
                    res.ErrorCategory, res.BlockedStep, res.Message);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            log.LogWarning("Supabase pgvector startup probe failed ({Msg}); falling back cleanly to lexical retrieval.", ex.Message);
        }
    }
}
