using Microsoft.AspNetCore.Mvc;
using Tars.Application.DTOs.Vector;
using Tars.Application.Interfaces.Services;

namespace Tars.Api.Controllers;

[Route("api/vector")]
public sealed class VectorController(
    IQdrantVectorService qdrant,
    IQdrantSettingsService qdrantSettings,
    IQdrantSyncService qdrantSync,
    ILogger<VectorController> log) : ApiControllerBase
{
    [HttpGet("settings")]
    public async Task<ActionResult<VectorSettingsDto>> GetSettings(CancellationToken ct) =>
        Ok(await qdrantSettings.GetSettingsAsync(ct));

    [HttpPut("settings")]
    public async Task<ActionResult<VectorSettingsDto>> SaveSettings(VectorSettingsUpdateDto dto, CancellationToken ct)
    {
        try
        {
            var saved = await qdrantSettings.SaveSettingsAsync(dto, ct);
            qdrant.ResetCollectionEnsured();
            return Ok(saved);
        }
        catch (ArgumentException ex)
        {
            return BadRequestError(ex.Message);
        }
    }

    /// <summary>Strictly read-only connectivity probe against candidate or active Qdrant settings (`GET /collections`).</summary>
    [HttpPost("settings/validate")]
    public async Task<ActionResult<VectorVerifyResultDto>> ValidateSettings(VectorTokenValidateDto? dto, CancellationToken ct)
    {
        await qdrantSettings.EnsureLoadedAsync(ct);
        var resolved = qdrantSettings.Resolve(dto);
        var result = await qdrant.VerifyConnectivityAsync(resolved.Settings, ct);
        if (string.IsNullOrWhiteSpace(dto?.Token) && resolved.Settings.HasToken)
            await qdrantSettings.RecordValidationAsync(resolved.Settings.Token, result.Connected, ct);
        return Ok(result);
    }

    /// <summary>Strictly read-only connectivity check against Qdrant Cloud (`GET /collections`).</summary>
    [HttpGet("verify")]
    [HttpPost("verify")]
    public async Task<ActionResult<VectorVerifyResultDto>> Verify(CancellationToken ct) =>
        Ok(await qdrant.VerifyConnectivityAsync(ct));

    [HttpPost("sync")]
    public async Task<ActionResult<VectorSyncResultDto>> SyncAll(CancellationToken ct)
    {
        if (!await qdrant.IsConfiguredAsync(ct))
            return ConflictError("Qdrant Cloud is not configured (ensure Qdrant is enabled and an API key is configured in AI Settings & Usage or QDRANT_API_KEY).");
        try
        {
            return await qdrantSync.SyncAllAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            var (status, cat, step, msg) = qdrant.DescribeFailure(ex);
            log.LogWarning("Qdrant SyncAll failed ({Category} at {Step}): {Msg}", cat, step, msg);
            return Fail(status, msg);
        }
    }
}
