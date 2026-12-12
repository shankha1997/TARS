using Microsoft.AspNetCore.Mvc;
using Tars.Api.Models;
using Tars.Api.Services;

namespace Tars.Api.Controllers;

[Route("api/settings/ai")]
public sealed class AiSettingsController(AiSettingsService aiSettings) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AiSettingsDto>> Get(CancellationToken ct) =>
        Ok(await aiSettings.GetSettingsAsync(ct));

    [HttpPut]
    public async Task<ActionResult<AiSettingsDto>> Save(AiSettingsUpdateDto dto, CancellationToken ct) =>
        Ok(await aiSettings.SaveSettingsAsync(dto, ct));

    [HttpPost("validate")]
    public async Task<ActionResult<AiKeyValidationResultDto>> Validate(AiKeyValidateDto? dto, CancellationToken ct) =>
        Ok(await aiSettings.ValidateKeyAsync(dto?.ApiKey, ct));
}
