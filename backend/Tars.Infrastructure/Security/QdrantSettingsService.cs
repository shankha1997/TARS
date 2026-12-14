using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tars.Application.Common;
using Tars.Application.DTOs.Vector;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Domain.Catalog;
using Tars.Domain.Entities;

namespace Tars.Infrastructure.Security;

public sealed class QdrantSettingsService(
    IAiSettingsRepository repo,
    IDataProtectionProvider dataProtection,
    IConfiguration configuration,
    IOptions<QdrantOptions> defaults,
    ILogger<QdrantSettingsService> log) : IQdrantSettingsService
{
    public const string ProviderName = "Qdrant";
    private readonly IDataProtector _protector = dataProtection.CreateProtector("SupportAgent.QdrantApiKey.v1");
    private readonly QdrantOptions _defaults = defaults.Value;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private volatile Snapshot? _snapshot;

    private sealed record StoredOverrides(bool? Enabled, string? Endpoint, string? CollectionName);

    private sealed record Snapshot(
        string? DecryptedToken,
        string? TokenLast4,
        bool IsValidated,
        DateTime? LastValidatedAt,
        StoredOverrides Overrides);

    public async Task EnsureLoadedAsync(CancellationToken ct = default)
    {
        if (_snapshot is not null) return;
        await _lock.WaitAsync(ct);
        try
        {
            if (_snapshot is not null) return;
            var row = await repo.GetAsync(ProviderName);
            _snapshot = BuildSnapshot(row);
        }
        finally { _lock.Release(); }
    }

    public async Task<VectorSettingsDto> GetSettingsAsync(CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        return ToDto(Resolve(null));
    }

    public async Task<VectorSettingsDto> SaveSettingsAsync(VectorSettingsUpdateDto dto, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        await _lock.WaitAsync(ct);
        try
        {
            var existing = await repo.GetAsync(ProviderName) ?? new AiProviderSetting
            {
                Provider = ProviderName,
                DefaultModel = _defaults.CollectionName,
                DefaultAnalysisMode = AnalysisModes.Balanced,
                EmbeddingModel = "gemini-embedding-001",
                QuotaTier = QuotaTiers.Free
            };

            var cur = ParseOverrides(existing.ModelLimitsJson);
            var enabled = dto.Enabled ?? cur.Enabled;
            var endpoint = dto.Endpoint is not null ? CleanEndpointOrThrow(dto.Endpoint) : cur.Endpoint;
            var collection = dto.CollectionName is not null ? CleanOrNull(dto.CollectionName) : cur.CollectionName;

            if (dto.ClearToken)
            {
                existing.ApiKeyEnc = null;
                existing.ApiKeyLast4 = null;
                existing.IsValidated = false;
                existing.LastValidatedAt = null;
            }
            else if (!string.IsNullOrWhiteSpace(dto.Token))
            {
                var trimmed = dto.Token.Trim();
                existing.ApiKeyEnc = _protector.Protect(trimmed);
                existing.ApiKeyLast4 = MaskLast4(trimmed);
                existing.IsValidated = false;
                existing.LastValidatedAt = null;
            }
            else if (dto.Endpoint is not null || dto.CollectionName is not null)
            {
                existing.IsValidated = false;
                existing.LastValidatedAt = null;
            }

            var updatedOverrides = new StoredOverrides(enabled, endpoint, collection);
            existing.DefaultModel = collection ?? _defaults.CollectionName;
            existing.ModelLimitsJson = JsonSerializer.Serialize(updatedOverrides, JsonDefaults.Web);

            await repo.UpsertAsync(existing);
            _snapshot = BuildSnapshot(existing);
            return ToDto(Resolve(null));
        }
        finally { _lock.Release(); }
    }

    public async Task RecordValidationAsync(string testedToken, bool connected, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        var snap = _snapshot;
        if (snap is null) return;

        var checkedAt = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(snap.DecryptedToken) && string.Equals(snap.DecryptedToken, testedToken, StringComparison.Ordinal))
        {
            try
            {
                await repo.UpdateValidationAsync(ProviderName, connected, checkedAt);
            }
            catch (Exception ex)
            {
                log.LogWarning("Could not persist Qdrant validation status ({Msg}).", ex.Message);
            }
        }
        _snapshot = snap with { IsValidated = connected, LastValidatedAt = checkedAt };
    }

    public QdrantResolvedConfig Resolve(VectorTokenValidateDto? candidate = null)
    {
        var baseTuple = _defaults.Resolve(configuration["Qdrant:Url"], configuration["Qdrant:ApiKey"]);
        var snap = _snapshot;

        var enabled = candidate is not null ? true : (snap?.Overrides.Enabled ?? baseTuple.Enabled);
        var endpoint = FirstNonEmpty(
            candidate?.Endpoint?.Trim().TrimEnd('/'),
            snap?.Overrides.Endpoint,
            baseTuple.Url);
        var collection = FirstNonEmpty(
            candidate?.CollectionName?.Trim(),
            snap?.Overrides.CollectionName,
            baseTuple.CollectionName);

        var candidateToken = string.IsNullOrWhiteSpace(candidate?.Token) ? null : candidate.Token.Trim();
        var (token, source, last4) = ResolveTokenSource(candidateToken, snap, baseTuple.ApiKey);

        var settings = new QdrantConnectionSettings(enabled, endpoint, token, collection, baseTuple.TimeoutSeconds);
        return new QdrantResolvedConfig(
            Settings: settings,
            TokenLast4: last4,
            TokenSource: source,
            IsValidated: snap?.IsValidated ?? false,
            LastValidatedAt: snap?.LastValidatedAt);
    }

    public static bool IsValidHttpsOrLoopbackEndpoint(string endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));

    private (string Token, string Source, string? Last4) ResolveTokenSource(string? candidateToken, Snapshot? snap, string envOrCfgToken)
    {
        if (!string.IsNullOrWhiteSpace(candidateToken))
            return (candidateToken, "Candidate", MaskLast4(candidateToken));

        if (!string.IsNullOrWhiteSpace(snap?.DecryptedToken))
            return (snap.DecryptedToken, "UiDpapi", snap.TokenLast4 ?? MaskLast4(snap.DecryptedToken));

        var cfgTok = configuration["Qdrant:ApiKey"];
        if (!string.IsNullOrWhiteSpace(cfgTok))
            return (cfgTok.Trim(), "UserSecrets", MaskLast4(cfgTok.Trim()));

        var envTok = Environment.GetEnvironmentVariable("QDRANT_API_KEY");
        if (!string.IsNullOrWhiteSpace(envTok))
            return (envTok.Trim(), "Environment", MaskLast4(envTok.Trim()));

        if (!string.IsNullOrWhiteSpace(envOrCfgToken))
            return (envOrCfgToken, "Configuration", MaskLast4(envOrCfgToken));

        return ("", "None", null);
    }

    private Snapshot BuildSnapshot(AiProviderSetting? row)
    {
        var decrypted = TryUnprotect(row?.ApiKeyEnc);
        return new Snapshot(
            DecryptedToken: string.IsNullOrWhiteSpace(decrypted) ? null : decrypted.Trim(),
            TokenLast4: row?.ApiKeyLast4,
            IsValidated: row?.IsValidated ?? false,
            LastValidatedAt: row?.LastValidatedAt,
            Overrides: ParseOverrides(row?.ModelLimitsJson));
    }

    private string? TryUnprotect(string? enc)
    {
        if (string.IsNullOrWhiteSpace(enc)) return null;
        try { return _protector.Unprotect(enc); }
        catch (Exception ex)
        {
            log.LogWarning("Could not decrypt stored Qdrant API key ({Msg}); reconfigure it in AI Settings.", ex.Message);
            return null;
        }
    }

    private static StoredOverrides ParseOverrides(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new StoredOverrides(null, null, null);
        try { return JsonSerializer.Deserialize<StoredOverrides>(json, JsonDefaults.Web) ?? new StoredOverrides(null, null, null); }
        catch { return new StoredOverrides(null, null, null); }
    }

    private static string? CleanEndpointOrThrow(string raw)
    {
        var trimmed = raw.Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(trimmed)) return null;
        if (!IsValidHttpsOrLoopbackEndpoint(trimmed))
            throw new ArgumentException("Qdrant URL must be a valid HTTPS URL (e.g. https://<cluster>.cloud.qdrant.io) or loopback.");
        return trimmed;
    }

    private static string? CleanOrNull(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string? MaskLast4(string? tok) => string.IsNullOrWhiteSpace(tok) ? null : tok.Length <= 4 ? tok : tok[^4..];

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
            if (!string.IsNullOrWhiteSpace(v)) return v;
        return "";
    }

    private static VectorSettingsDto ToDto(QdrantResolvedConfig resolved) => new(
        Provider: ProviderName,
        Enabled: resolved.Settings.Enabled,
        Endpoint: resolved.Settings.Endpoint,
        CollectionName: resolved.Settings.CollectionName,
        HasToken: resolved.Settings.HasToken,
        TokenLast4: resolved.TokenLast4,
        TokenSource: resolved.TokenSource,
        IsValidated: resolved.IsValidated,
        LastValidatedAt: resolved.LastValidatedAt);
}
