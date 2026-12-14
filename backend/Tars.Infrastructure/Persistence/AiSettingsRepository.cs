using System.Data;
using Dapper;
using Tars.Application.Interfaces.Repositories;
using Tars.Domain.Entities;

namespace Tars.Infrastructure.Persistence;

public sealed class AiSettingsRepository(IDbConnectionFactory db) : IAiSettingsRepository
{
    public async Task<AiProviderSetting?> GetAsync(string provider = "Gemini")
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<AiProviderSetting>(
            "dbo.usp_AiSettings_GetByProvider",
            new { Provider = provider },
            commandType: CommandType.StoredProcedure);
    }

    public async Task UpsertAsync(AiProviderSetting s)
    {
        using var c = await db.OpenAsync();
        await c.ExecuteAsync(
            "dbo.usp_AiSettings_Upsert",
            new
            {
                s.Provider,
                s.ApiKeyEnc,
                s.ApiKeyLast4,
                s.DefaultModel,
                s.DefaultAnalysisMode,
                s.EmbeddingModel,
                s.QuotaTier,
                s.ModelLimitsJson,
                s.IsValidated,
                s.LastValidatedAt
            },
            commandType: CommandType.StoredProcedure);
    }

    public async Task UpdateValidationAsync(string provider, bool isValidated, DateTime? validatedAt)
    {
        using var c = db.Create();
        await c.ExecuteAsync(
            "dbo.usp_AiSettings_UpdateValidation",
            new { Provider = provider, IsValidated = isValidated, ValidatedAt = validatedAt },
            commandType: CommandType.StoredProcedure);
    }
}
