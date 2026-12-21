using Microsoft.AspNetCore.Mvc;
using Tars.Application.DTOs.Chat;
using Tars.Application.Interfaces.Services;

namespace Tars.Api.Controllers;

/// <summary>Spoken answers with step-timed images (spec answer-narration.md). Errors surface as DomainException status codes.</summary>
[Route("api/chat/narration")]
public sealed class NarrationController(INarrationService narration) : ApiControllerBase
{
    [HttpPost]
    public async Task<ActionResult<NarrationDto>> Create(NarrationRequestDto dto, CancellationToken ct) =>
        Ok(await narration.NarrateAsync(dto.SessionId, dto.MessageId, ct));
}
