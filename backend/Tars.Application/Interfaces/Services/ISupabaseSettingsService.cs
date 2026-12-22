using Tars.Application.DTOs.Settings;

namespace Tars.Application.Interfaces.Services;

public interface ISupabaseSettingsService
{
    SupabaseSettingsDto GetSettings();
    Task<SupabaseCheckResultDto> ValidateAsync(CancellationToken ct = default);
    Task<SupabaseCheckResultDto> ConnectAsync(SupabaseConnectDto dto, CancellationToken ct = default);
    SupabaseSettingsDto Disconnect();
}
