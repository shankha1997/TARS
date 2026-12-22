using Microsoft.AspNetCore.Mvc;
using Tars.Application.DTOs.Settings;
using Tars.Application.Interfaces.Services;

namespace Tars.Api.Controllers;

/// <summary>Supabase connection used by this TARS instance (spec open-source-voice-agent.md).</summary>
[Route("api/settings/supabase")]
public sealed class SupabaseSettingsController(ISupabaseSettingsService supabase) : ApiControllerBase
{
    [HttpGet]
    public ActionResult<SupabaseSettingsDto> Get() => Ok(supabase.GetSettings());

    [HttpPut]
    public async Task<ActionResult<SupabaseCheckResultDto>> Connect(SupabaseConnectDto dto, CancellationToken ct) =>
        Ok(await supabase.ConnectAsync(dto, ct));

    [HttpPost("validate")]
    public async Task<ActionResult<SupabaseCheckResultDto>> Validate(CancellationToken ct) =>
        Ok(await supabase.ValidateAsync(ct));

    [HttpDelete]
    public ActionResult<SupabaseSettingsDto> Disconnect() => Ok(supabase.Disconnect());
}
