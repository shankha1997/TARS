using Tars.Domain.Entities;

namespace Tars.Application.Interfaces.Repositories;

public interface IAiSettingsRepository
{
    Task<AiProviderSetting?> GetAsync(string provider = "Gemini");
    Task UpsertAsync(AiProviderSetting setting);
    Task UpdateValidationAsync(string provider, bool isValidated, DateTime? validatedAt);
}
