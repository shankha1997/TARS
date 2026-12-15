using Dapper;
using Tars.Application.Interfaces.Repositories;
using Tars.Domain.Entities;

namespace Tars.Infrastructure.Persistence;

public sealed class AiSettingsRepository(IDbConnectionFactory db) : IAiSettingsRepository
{
    public async Task<AiProviderSetting?> GetAsync(string provider = "Gemini")
    {
        const string sql = """
            SELECT setting_id AS "SettingId",
                   provider AS "Provider",
                   api_key_enc AS "ApiKeyEnc",
                   api_key_last4 AS "ApiKeyLast4",
                   default_model AS "DefaultModel",
                   default_analysis_mode AS "DefaultAnalysisMode",
                   embedding_model AS "EmbeddingModel",
                   quota_tier AS "QuotaTier",
                   model_limits_json AS "ModelLimitsJson",
                   is_validated AS "IsValidated",
                   last_validated_at AS "LastValidatedAt",
                   updated_at AS "UpdatedAt"
            FROM public.ai_provider_settings
            WHERE provider = @Provider;
            """;

        using var c = await db.OpenAsync();
        return await c.QuerySingleOrDefaultAsync<AiProviderSetting>(sql, new { Provider = provider });
    }

    public async Task UpsertAsync(AiProviderSetting s)
    {
        const string sql = """
            INSERT INTO public.ai_provider_settings
                (provider, api_key_enc, api_key_last4, default_model, default_analysis_mode,
                 embedding_model, quota_tier, model_limits_json, is_validated, last_validated_at, updated_at)
            VALUES
                (@Provider, @ApiKeyEnc, @ApiKeyLast4, @DefaultModel, @DefaultAnalysisMode,
                 @EmbeddingModel, @QuotaTier, @ModelLimitsJson, @IsValidated, @LastValidatedAt, now())
            ON CONFLICT (provider) DO UPDATE
            SET api_key_enc           = EXCLUDED.api_key_enc,
                api_key_last4         = EXCLUDED.api_key_last4,
                default_model         = EXCLUDED.default_model,
                default_analysis_mode = EXCLUDED.default_analysis_mode,
                embedding_model       = EXCLUDED.embedding_model,
                quota_tier            = EXCLUDED.quota_tier,
                model_limits_json     = EXCLUDED.model_limits_json,
                is_validated          = EXCLUDED.is_validated,
                last_validated_at     = EXCLUDED.last_validated_at,
                updated_at            = now();
            """;

        using var c = await db.OpenAsync();
        await c.ExecuteAsync(sql, new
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
            LastValidatedAt = AsUtc(s.LastValidatedAt)
        });
    }

    public async Task UpdateValidationAsync(string provider, bool isValidated, DateTime? validatedAt)
    {
        const string sql = """
            UPDATE public.ai_provider_settings
            SET is_validated      = @IsValidated,
                last_validated_at = @ValidatedAt,
                updated_at        = now()
            WHERE provider = @Provider;
            """;

        using var c = await db.OpenAsync();
        await c.ExecuteAsync(sql, new { Provider = provider, IsValidated = isValidated, ValidatedAt = AsUtc(validatedAt) });
    }

    private static DateTime? AsUtc(DateTime? dt) =>
        dt is DateTime d ? (d.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : d.ToUniversalTime()) : null;
}
