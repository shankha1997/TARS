using Tars.Application.DTOs.Settings;

namespace Tars.Application.Interfaces.Services;

public interface IAiSettingsService
{
    Task<AiRuntimeConfig> GetRuntimeAsync(CancellationToken ct = default);
    Task<AiSettingsDto> GetSettingsAsync(CancellationToken ct = default);
    Task<AiSettingsDto> SaveSettingsAsync(AiSettingsUpdateDto dto, CancellationToken ct = default);
    Task<AiKeyValidationResultDto> ValidateKeyAsync(string? candidateKey, CancellationToken ct = default);
    void InvalidateCache();
}
