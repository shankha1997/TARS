using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Tars.Api.Data;
using Tars.Api.Models;

namespace Tars.Api.Services;

public sealed record AiRuntimeConfig(
    string ApiKey,
    bool HasApiKey,
    string? ApiKeyLast4,
    bool IsValidated,
    DateTime? LastValidatedAt,
    bool IsMock,
    string DefaultModel,
    string DefaultAnalysisMode,
    string EmbeddingModel,
    string QuotaTier,
    Dictionary<string, ModelTierLimits> CustomLimits);

public sealed class AiSettingsService(
    AiSettingsRepository repo,
    IDataProtectionProvider dataProtection,
    IHttpClientFactory http,
    IOptions<GeminiOptions> geminiOptions,
    ILogger<AiSettingsService> log)
{
    public const string GeminiHttpClientName = "gemini";
    private const string ProviderName = "Gemini";
    private const string ModelsEndpoint = "https://generativelanguage.googleapis.com/v1beta/models";

    private readonly IDataProtector _protector = dataProtection.CreateProtector("SupportAgent.AiProviderKey.v1");
    private readonly GeminiOptions _defaults = geminiOptions.Value;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private volatile AiRuntimeConfig? _cached;
    private volatile IReadOnlyList<string> _discoveredModels = [];

    public async Task<AiRuntimeConfig> GetRuntimeAsync(CancellationToken ct = default)
    {
        if (_cached is { } hit) return hit;
        await _lock.WaitAsync(ct);
        try
        {
            if (_cached is { } hit2) return hit2;
            var row = await repo.GetAsync(ProviderName);
            var cfg = BuildRuntime(row);
            _cached = cfg;
            return cfg;
        }
        finally { _lock.Release(); }
    }

    public async Task<AiSettingsDto> GetSettingsAsync(CancellationToken ct = default)
    {
        var cfg = await GetRuntimeAsync(ct);
        return ToDto(cfg);
    }

    public async Task<AiSettingsDto> SaveSettingsAsync(AiSettingsUpdateDto dto, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var existing = await repo.GetAsync(ProviderName) ?? new AiProviderSetting
            {
                Provider = ProviderName,
                DefaultModel = _defaults.DefaultModel,
                DefaultAnalysisMode = AnalysisModes.Balanced,
                EmbeddingModel = _defaults.EmbeddingModel,
                QuotaTier = QuotaTiers.Free
            };

            if (dto.ClearApiKey)
            {
                existing.ApiKeyEnc = null;
                existing.ApiKeyLast4 = null;
                existing.IsValidated = false;
                existing.LastValidatedAt = null;
            }
            else if (!string.IsNullOrWhiteSpace(dto.ApiKey))
            {
                var trimmed = dto.ApiKey.Trim();
                existing.ApiKeyEnc = _protector.Protect(trimmed);
                existing.ApiKeyLast4 = trimmed.Length <= 4 ? trimmed : trimmed[^4..];
                existing.IsValidated = false;
                existing.LastValidatedAt = null;
            }

            if (!string.IsNullOrWhiteSpace(dto.DefaultModel))
                existing.DefaultModel = dto.DefaultModel.Trim();
            if (!string.IsNullOrWhiteSpace(dto.DefaultAnalysisMode))
                existing.DefaultAnalysisMode = AnalysisModes.Normalize(dto.DefaultAnalysisMode);
            if (!string.IsNullOrWhiteSpace(dto.EmbeddingModel))
                existing.EmbeddingModel = dto.EmbeddingModel.Trim();
            if (!string.IsNullOrWhiteSpace(dto.QuotaTier))
                existing.QuotaTier = QuotaTiers.Normalize(dto.QuotaTier);
            if (dto.ModelLimits is not null)
                existing.ModelLimitsJson = dto.ModelLimits.Count == 0
                    ? null
                    : JsonSerializer.Serialize(dto.ModelLimits, JsonDefaults.Web);

            await repo.UpsertAsync(existing);
            var updated = BuildRuntime(existing);
            _cached = updated;
            return ToDto(updated);
        }
        finally { _lock.Release(); }
    }

    public async Task<AiKeyValidationResultDto> ValidateKeyAsync(string? candidateKey, CancellationToken ct = default)
    {
        var cfg = await GetRuntimeAsync(ct);
        var supplied = string.IsNullOrWhiteSpace(candidateKey) ? null : candidateKey.Trim();
        var keyToTest = supplied ?? cfg.ApiKey;
        var checkedAt = DateTime.UtcNow;

        if (string.IsNullOrWhiteSpace(keyToTest))
        {
            return new AiKeyValidationResultDto(false, "No Gemini API key configured. Paste a key to validate.", null, checkedAt, []);
        }

        var last4 = keyToTest.Length <= 4 ? keyToTest : keyToTest[^4..];
        try
        {
            var client = http.CreateClient(GeminiHttpClientName);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{ModelsEndpoint}?pageSize=100");
            req.Headers.Add("x-goog-api-key", keyToTest);

            using var res = await client.SendAsync(req, timeout.Token);
            var txt = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
            {
                var errMsg = TryExtractErrorMessage(txt) ?? $"HTTP {(int)res.StatusCode}";
                log.LogWarning("Gemini API key validation failed: HTTP {Status} ({Msg})", (int)res.StatusCode, errMsg);
                if (supplied is null)
                {
                    await repo.UpdateValidationAsync(ProviderName, false, checkedAt);
                    InvalidateCache();
                }
                return new AiKeyValidationResultDto(false, $"Gemini rejected the API key: {errMsg}", last4, checkedAt, []);
            }

            var discovered = ParseDiscoveredModels(txt);
            _discoveredModels = discovered;

            if (supplied is null || string.Equals(supplied, cfg.ApiKey, StringComparison.Ordinal))
            {
                var row = await repo.GetAsync(ProviderName);
                if (row is null && !string.IsNullOrWhiteSpace(_defaults.ApiKey))
                {
                    await repo.UpsertAsync(new AiProviderSetting
                    {
                        Provider = ProviderName,
                        ApiKeyEnc = null,
                        ApiKeyLast4 = last4,
                        DefaultModel = cfg.DefaultModel,
                        DefaultAnalysisMode = cfg.DefaultAnalysisMode,
                        EmbeddingModel = cfg.EmbeddingModel,
                        QuotaTier = cfg.QuotaTier,
                        IsValidated = true,
                        LastValidatedAt = checkedAt
                    });
                }
                else
                {
                    await repo.UpdateValidationAsync(ProviderName, true, checkedAt);
                }
                InvalidateCache();
            }

            return new AiKeyValidationResultDto(
                true,
                $"Connected to Gemini API. Discovered {discovered.Count} available model(s).",
                last4,
                checkedAt,
                discovered);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogWarning("Gemini API key validation request failed: {Msg}", ex.Message);
            return new AiKeyValidationResultDto(false, $"Could not reach Gemini API: {ex.Message}", last4, checkedAt, []);
        }
    }

    public void InvalidateCache() => _cached = null;

    private AiRuntimeConfig BuildRuntime(AiProviderSetting? row)
    {
        var decrypted = TryUnprotect(row?.ApiKeyEnc);
        var fallbackKey = string.IsNullOrWhiteSpace(_defaults.ApiKey) ? "" : _defaults.ApiKey.Trim();
        var effectiveKey = !string.IsNullOrWhiteSpace(decrypted) ? decrypted! : fallbackKey;
        var hasKey = !string.IsNullOrWhiteSpace(effectiveKey);
        var last4 = !string.IsNullOrWhiteSpace(row?.ApiKeyLast4)
            ? row!.ApiKeyLast4
            : hasKey ? (effectiveKey.Length <= 4 ? effectiveKey : effectiveKey[^4..]) : null;

        var customLimits = ParseLimits(row?.ModelLimitsJson);
        var defaultModel = string.IsNullOrWhiteSpace(row?.DefaultModel) ? _defaults.DefaultModel : row!.DefaultModel;
        var mode = AnalysisModes.Normalize(row?.DefaultAnalysisMode);
        var embedModel = string.IsNullOrWhiteSpace(row?.EmbeddingModel) ? _defaults.EmbeddingModel : row!.EmbeddingModel;
        var quotaTier = QuotaTiers.Normalize(row?.QuotaTier);
        var isMock = _defaults.MockGemini || !hasKey;

        return new AiRuntimeConfig(
            ApiKey: effectiveKey,
            HasApiKey: hasKey,
            ApiKeyLast4: last4,
            IsValidated: row?.IsValidated ?? false,
            LastValidatedAt: row?.LastValidatedAt,
            IsMock: isMock,
            DefaultModel: defaultModel,
            DefaultAnalysisMode: mode,
            EmbeddingModel: embedModel,
            QuotaTier: quotaTier,
            CustomLimits: customLimits);
    }

    private AiSettingsDto ToDto(AiRuntimeConfig cfg)
    {
        var discoveredSet = _discoveredModels.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var models = new List<AvailableModelDto>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var m in ModelCatalog.BuiltIn)
        {
            seen.Add(m.ModelId);
            models.Add(new AvailableModelDto(
                m.ModelId,
                m.DisplayName,
                m.RecommendedMode,
                m.TierSummary,
                m.Description,
                m.IsEmbedding,
                discoveredSet.Contains(m.ModelId),
                ModelCatalog.LimitsFor(m.ModelId, cfg.QuotaTier, cfg.CustomLimits)));
        }

        foreach (var id in _discoveredModels)
        {
            if (!seen.Add(id)) continue;
            var isEmbed = id.Contains("embed", StringComparison.OrdinalIgnoreCase);
            models.Add(new AvailableModelDto(
                id,
                id,
                AnalysisModes.Balanced,
                "Discovered Live",
                "Model discovered dynamically from Gemini /v1beta/models.",
                isEmbed,
                true,
                ModelCatalog.LimitsFor(id, cfg.QuotaTier, cfg.CustomLimits)));
        }

        var modes = AnalysisModes.Profiles.Values
            .Select(p => new AnalysisModeDto(p.Mode, p.Label, p.DefaultModel, p.TopK, p.MaxVisuals, p.PromptInstruction))
            .ToList();

        return new AiSettingsDto(
            Provider: ProviderName,
            HasApiKey: cfg.HasApiKey,
            ApiKeyLast4: cfg.ApiKeyLast4,
            IsValidated: cfg.IsValidated,
            LastValidatedAt: cfg.LastValidatedAt,
            IsMock: cfg.IsMock,
            DefaultModel: cfg.DefaultModel,
            DefaultAnalysisMode: cfg.DefaultAnalysisMode,
            EmbeddingModel: cfg.EmbeddingModel,
            QuotaTier: cfg.QuotaTier,
            ModelLimits: cfg.CustomLimits,
            AvailableModels: models,
            AnalysisModes: modes);
    }

    private string? TryUnprotect(string? enc)
    {
        if (string.IsNullOrWhiteSpace(enc)) return null;
        try { return _protector.Unprotect(enc); }
        catch (Exception ex)
        {
            log.LogWarning("Could not decrypt stored Gemini API key ({Msg}); reconfigure it in AI Settings.", ex.Message);
            return null;
        }
    }

    private static Dictionary<string, ModelTierLimits> ParseLimits(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new(StringComparer.OrdinalIgnoreCase);
        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, ModelTierLimits>>(json, JsonDefaults.Web);
            return parsed is null
                ? new(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, ModelTierLimits>(parsed, StringComparer.OrdinalIgnoreCase);
        }
        catch { return new(StringComparer.OrdinalIgnoreCase); }
    }

    private static List<string> ParseDiscoveredModels(string json)
    {
        var list = new List<string>();
        try
        {
            var root = JsonNode.Parse(json);
            foreach (var item in root?["models"]?.AsArray() ?? new JsonArray())
            {
                var name = item?["name"]?.GetValue<string>() ?? "";
                if (string.IsNullOrWhiteSpace(name)) continue;
                var shortName = name.StartsWith("models/", StringComparison.OrdinalIgnoreCase) ? name[7..] : name;
                var methods = (item?["supportedGenerationMethods"]?.AsArray() ?? new JsonArray())
                    .Select(x => x?.GetValue<string>() ?? "")
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (methods.Contains("generateContent") || methods.Contains("embedContent"))
                    list.Add(shortName);
            }
        }
        catch { /* ignore malformed model list */ }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string? TryExtractErrorMessage(string txt)
    {
        try { return JsonNode.Parse(txt)?["error"]?["message"]?.GetValue<string>(); }
        catch { return null; }
    }
}
