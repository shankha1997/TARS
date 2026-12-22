using Tars.Application.DTOs.Settings;

namespace Tars.Application.Interfaces.Services;

public interface IVoiceSettingsService
{
    Task<VoiceRuntimeConfig> GetRuntimeAsync(CancellationToken ct = default);
    Task<VoiceSettingsDto> GetSettingsAsync(CancellationToken ct = default);
    Task<VoiceSettingsDto> SaveSettingsAsync(VoiceSettingsUpdateDto dto, CancellationToken ct = default);
    Task<VoiceKeyValidationResultDto> ValidateKeyAsync(string? candidateKey, CancellationToken ct = default);
    void InvalidateCache();
}
