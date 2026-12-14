using Tars.Application.DTOs.Vector;

namespace Tars.Application.Interfaces.Services;

public interface IQdrantSettingsService
{
    Task EnsureLoadedAsync(CancellationToken ct = default);
    Task<VectorSettingsDto> GetSettingsAsync(CancellationToken ct = default);
    Task<VectorSettingsDto> SaveSettingsAsync(VectorSettingsUpdateDto dto, CancellationToken ct = default);
    Task RecordValidationAsync(string testedToken, bool connected, CancellationToken ct = default);
    QdrantResolvedConfig Resolve(VectorTokenValidateDto? candidate = null);
}
