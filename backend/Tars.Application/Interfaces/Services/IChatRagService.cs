using Tars.Application.DTOs.Chat;
using Tars.Domain.Entities;

namespace Tars.Application.Interfaces.Services;

public interface IChatRagService
{
    Task<ChatResponseDto> AskAsync(
        Project project,
        ChatRequestDto dto,
        string source = "Playground",
        CancellationToken ct = default,
        Func<ChatStreamEvent, Task>? emit = null);

    Task<ChatSessionDetailDto?> GetSessionDetailAsync(Guid sessionId);
}
