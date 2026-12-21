using Microsoft.AspNetCore.Mvc;
using Tars.Application.DTOs.Settings;
using Tars.Application.Interfaces.Services;

namespace Tars.Api.Controllers;

/// <summary>ElevenLabs key for answer narration (spec answer-narration.md AC-8).</summary>
[Route("api/settings/voice")]
public sealed class VoiceSettingsController(IVoiceSettingsService voice) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult<VoiceSettingsDto>> Get(CancellationToken ct) =>
        Ok(await voice.GetSettingsAsync(ct));

    [HttpPut]
    public async Task<ActionResult<VoiceSettingsDto>> Save(VoiceSettingsUpdateDto dto, CancellationToken ct) =>
        Ok(await voice.SaveSettingsAsync(dto, ct));

    [HttpPost("validate")]
    public async Task<ActionResult<VoiceKeyValidationResultDto>> Validate(VoiceKeyValidateDto? dto, CancellationToken ct) =>
        Ok(await voice.ValidateKeyAsync(dto?.ApiKey, ct));
}
