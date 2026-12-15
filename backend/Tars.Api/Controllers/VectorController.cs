using Microsoft.AspNetCore.Mvc;
using Tars.Application.DTOs.Vector;
using Tars.Application.Interfaces.Services;

namespace Tars.Api.Controllers;

[Route("api/vector")]
public sealed class VectorController(
    IVectorStoreService vectorStore,
    IVectorSyncService vectorSync,
    ILogger<VectorController> log) : ApiControllerBase
{
    [HttpGet("settings")]
    public async Task<ActionResult<VectorSettingsDto>> GetSettings(CancellationToken ct)
    {
        var status = await vectorStore.GetReadOnlyStatusAsync(ct);
        return Ok(new VectorSettingsDto(
            Provider: "Supabase pgvector",
            Enabled: vectorStore.IsEnabled,
            Endpoint: vectorStore.EndpointHost,
            CollectionName: "public.module_doc_chunks",
            HasToken: vectorStore.IsConfigured,
            TokenLast4: null,
            TokenSource: "Environment",
            IsValidated: status.Connected && status.ExtensionEnabled,
            LastValidatedAt: null));
    }

    /// <summary>Read-only connectivity and pgvector extension check against Supabase PostgreSQL.</summary>
    [HttpGet("verify")]
    [HttpPost("verify")]
    public async Task<ActionResult<VectorVerifyResultDto>> Verify(CancellationToken ct) =>
        Ok(await vectorStore.VerifyConnectivityAsync(ct));

    [HttpPost("sync")]
    public async Task<ActionResult<VectorSyncResultDto>> SyncAll(CancellationToken ct)
    {
        if (!await vectorStore.IsConfiguredAsync(ct))
            return ConflictError("Supabase pgvector search is disabled (SUPABASE_VECTOR_ENABLED=false).");
        try
        {
            return await vectorSync.SyncAllAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            var (status, cat, step, msg) = vectorStore.DescribeFailure(ex);
            log.LogWarning("Supabase pgvector SyncAll failed ({Category} at {Step}): {Msg}", cat, step, msg);
            return Fail(status, msg);
        }
    }
}
