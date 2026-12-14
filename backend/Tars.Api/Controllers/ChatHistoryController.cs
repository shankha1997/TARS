using Microsoft.AspNetCore.Mvc;
using Tars.Application.DTOs.Chat;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;

namespace Tars.Api.Controllers;

[Route("api/chat-history")]
public sealed class ChatHistoryController(
    IChatHistoryRepository repo,
    IChatRagService chatRag) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ChatSessionPageDto>> List(
        [FromQuery] int? projectId,
        [FromQuery] string? search,
        [FromQuery] string? source,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 30) =>
        Ok(await repo.ListSessionsAsync(projectId, search, source, page, pageSize));

    [HttpGet("{sessionId:guid}")]
    public async Task<ActionResult<ChatSessionDetailDto>> Get(Guid sessionId)
    {
        var detail = await chatRag.GetSessionDetailAsync(sessionId);
        return detail is null ? NotFoundError($"Chat session {sessionId} was not found.") : Ok(detail);
    }

    [HttpPatch("{sessionId:guid}")]
    public async Task<IActionResult> Rename(Guid sessionId, ChatSessionRenameDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Title))
            return BadRequestError("Title is required.");
        if (!await repo.RenameAsync(sessionId, dto.Title))
            return NotFoundError($"Chat session {sessionId} was not found.");
        return NoContent();
    }

    [HttpDelete("{sessionId:guid}")]
    public async Task<IActionResult> Delete(Guid sessionId)
    {
        if (!await repo.DeleteAsync(sessionId))
            return NotFoundError($"Chat session {sessionId} was not found.");
        return NoContent();
    }

    [HttpDelete]
    public async Task<ActionResult<object>> Clear([FromQuery] int? projectId)
    {
        var deleted = await repo.ClearAsync(projectId);
        return Ok(new { deleted });
    }
}
