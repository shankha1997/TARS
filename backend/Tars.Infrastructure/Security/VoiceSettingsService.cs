using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tars.Application.DTOs.Settings;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Domain.Entities;
using Tars.Domain.Exceptions;

namespace Tars.Infrastructure.Security;

/// <summary>
/// ElevenLabs key management (spec answer-narration.md AC-8). The key saved in Settings is DPAPI-encrypted in
/// ai_provider_settings (provider = ElevenLabs) and wins over ELEVENLABS_API_KEY; .env stays the fallback.
/// </summary>
public sealed class VoiceSettingsService(
    IAiSettingsRepository repo,
    IDataProtectionProvider dataProtection,
    IElevenLabsClient tts,
    IOptions<ElevenLabsOptions> options,
    ILogger<VoiceSettingsService> log) : IVoiceSettingsService
{
    public const string ProviderName = "ElevenLabs";

    private readonly IDataProtector _protector = dataProtection.CreateProtector("SupportAgent.ElevenLabsKey.v1");
    private readonly SemaphoreSlim _lock = new(1, 1);
    private volatile VoiceRuntimeConfig? _cached;

    private ElevenLabsOptions Defaults => options.Value;

    public async Task<VoiceRuntimeConfig> GetRuntimeAsync(CancellationToken ct = default)
    {
        if (_cached is { } hit) return hit;
        await _lock.WaitAsync(ct);
        try
        {
            return _cached ??= BuildRuntime(await repo.GetAsync(ProviderName));
        }
        finally { _lock.Release(); }
    }

    public async Task<VoiceSettingsDto> GetSettingsAsync(CancellationToken ct = default) => ToDto(await GetRuntimeAsync(ct));

    public async Task<VoiceSettingsDto> SaveSettingsAsync(VoiceSettingsUpdateDto dto, CancellationToken ct = default)
    {
        var key = dto.ApiKey?.Trim();
        if (!dto.ClearApiKey && string.IsNullOrEmpty(key))
            throw new DomainException("Paste an ElevenLabs API key to save, or choose Clear Key.");

        await _lock.WaitAsync(ct);
        try
        {
            var row = await repo.GetAsync(ProviderName) ?? NewRow();
            row.ApiKeyEnc = dto.ClearApiKey ? null : _protector.Protect(key!);
            row.ApiKeyLast4 = dto.ClearApiKey ? null : Last4(key!);
            row.IsValidated = false;
            row.LastValidatedAt = null;
            await repo.UpsertAsync(row);
            _cached = null;
            log.LogInformation(dto.ClearApiKey ? "ElevenLabs key cleared from Settings" : "ElevenLabs key saved in Settings");
        }
        finally { _lock.Release(); }

        return await GetSettingsAsync(ct);
    }

    public async Task<VoiceKeyValidationResultDto> ValidateKeyAsync(string? candidateKey, CancellationToken ct = default)
    {
        var cfg = await GetRuntimeAsync(ct);
        var supplied = string.IsNullOrWhiteSpace(candidateKey) ? null : candidateKey.Trim();
        var key = supplied ?? cfg.ApiKey;
        var checkedAt = DateTime.UtcNow;
        if (string.IsNullOrWhiteSpace(key))
            return new(false, "No ElevenLabs API key configured. Paste a key to test it.", null, checkedAt);

        var testsKeyInUse = supplied is null || supplied == cfg.ApiKey;
        bool valid;
        string message;
        try
        {
            // Restricted keys may only have Text to Speech, so a 2-character synthesis is the one check that always applies.
            await tts.SynthesizeAsync("OK", key, ct);
            valid = true;
            message = $"Voice connection verified (voice {Defaults.VoiceId}, model {Defaults.ModelId}).";
        }
        catch (DomainException ex)
        {
            valid = false;
            message = ex.Message;
        }

        if (testsKeyInUse)
        {
            await _lock.WaitAsync(ct);
            try
            {
                var row = await repo.GetAsync(ProviderName) ?? NewRow();
                // .env key in use: remember which key the outcome is for, without storing the key.
                if (string.IsNullOrWhiteSpace(row.ApiKeyEnc) || cfg.Source != "settings")
                    row.ApiKeyLast4 = Last4(key);
                row.IsValidated = valid;
                row.LastValidatedAt = checkedAt;
                await repo.UpsertAsync(row);
                _cached = null;
            }
            finally { _lock.Release(); }
        }

        return new(valid, message, Last4(key), checkedAt);
    }

    public void InvalidateCache() => _cached = null;

    private VoiceRuntimeConfig BuildRuntime(AiProviderSetting? row)
    {
        string? decrypted = null;
        var unreadable = false;
        if (!string.IsNullOrWhiteSpace(row?.ApiKeyEnc))
        {
            try { decrypted = _protector.Unprotect(row.ApiKeyEnc); }
            catch (Exception ex)
            {
                unreadable = true;
                log.LogWarning("Could not decrypt stored ElevenLabs key ({Msg}); using ELEVENLABS_API_KEY if set.", ex.Message);
            }
        }

        var envKey = Defaults.ApiKey?.Trim() ?? "";
        var (key, source) = !string.IsNullOrWhiteSpace(decrypted) ? (decrypted!, "settings")
            : envKey.Length > 0 ? (envKey, "env")
            : ("", (string?)null);
        var last4 = source == "settings" ? row!.ApiKeyLast4 ?? Last4(key) : source == "env" ? Last4(key) : null;

        // A validation result only counts for the key that was checked.
        var validatedKeyMatches = row?.ApiKeyLast4 is not null && last4 == row.ApiKeyLast4;
        return new VoiceRuntimeConfig(
            key,
            source,
            last4,
            validatedKeyMatches && row!.IsValidated,
            validatedKeyMatches ? row!.LastValidatedAt : null,
            unreadable);
    }

    private VoiceSettingsDto ToDto(VoiceRuntimeConfig c) =>
        new(c.HasApiKey, c.Source, c.ApiKeyLast4, c.IsValidated, c.LastValidatedAt, c.StoredKeyUnreadable, Defaults.VoiceId, Defaults.ModelId);

    private AiProviderSetting NewRow() => new()
    {
        Provider = ProviderName,
        DefaultModel = Defaults.ModelId,
        DefaultAnalysisMode = "Balanced",
        EmbeddingModel = "-",
        QuotaTier = "Free"
    };

    private static string Last4(string key) => key.Length <= 4 ? key : key[^4..];
}
