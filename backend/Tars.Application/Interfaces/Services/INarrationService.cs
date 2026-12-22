using Tars.Application.DTOs.Chat;

namespace Tars.Application.Interfaces.Services;

public interface INarrationService
{
    Task<bool> IsEnabledAsync(CancellationToken ct = default);

    Task<NarrationDto> NarrateAsync(Guid sessionId, long messageId, CancellationToken ct = default);

    void ClearCache();
}
