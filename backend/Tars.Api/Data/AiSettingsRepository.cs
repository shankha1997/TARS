using Dapper;
using Tars.Api.Models;

namespace Tars.Api.Data;

public sealed class AiSettingsRepository(IDbConnectionFactory db)
{
    public async Task<AiProviderSetting?> GetAsync(string provider = "Gemini")
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<AiProviderSetting>(
            "SELECT * FROM dbo.AiProviderSettings WHERE Provider = @provider",
            new { provider });
    }

    public async Task UpsertAsync(AiProviderSetting s)
    {
        using var c = await db.OpenAsync();
        using var tx = c.BeginTransaction();
        var updated = await c.ExecuteAsync("""
            UPDATE dbo.AiProviderSettings
            SET ApiKeyEnc = @ApiKeyEnc,
                ApiKeyLast4 = @ApiKeyLast4,
                DefaultModel = @DefaultModel,
                DefaultAnalysisMode = @DefaultAnalysisMode,
                EmbeddingModel = @EmbeddingModel,
                QuotaTier = @QuotaTier,
                ModelLimitsJson = @ModelLimitsJson,
                IsValidated = @IsValidated,
                LastValidatedAt = @LastValidatedAt,
                UpdatedAt = SYSUTCDATETIME()
            WHERE Provider = @Provider
            """, s, tx);

        if (updated == 0)
        {
            await c.ExecuteAsync("""
                INSERT INTO dbo.AiProviderSettings
                    (Provider, ApiKeyEnc, ApiKeyLast4, DefaultModel, DefaultAnalysisMode, EmbeddingModel, QuotaTier, ModelLimitsJson, IsValidated, LastValidatedAt)
                VALUES
                    (@Provider, @ApiKeyEnc, @ApiKeyLast4, @DefaultModel, @DefaultAnalysisMode, @EmbeddingModel, @QuotaTier, @ModelLimitsJson, @IsValidated, @LastValidatedAt)
                """, s, tx);
        }
        tx.Commit();
    }

    public async Task UpdateValidationAsync(string provider, bool isValidated, DateTime? validatedAt)
    {
        using var c = db.Create();
        await c.ExecuteAsync("""
            UPDATE dbo.AiProviderSettings
            SET IsValidated = @isValidated, LastValidatedAt = @validatedAt, UpdatedAt = SYSUTCDATETIME()
            WHERE Provider = @provider
            """, new { provider, isValidated, validatedAt });
    }
}
