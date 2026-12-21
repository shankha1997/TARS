using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tars.Application.DTOs.Chat;
using Tars.Application.DTOs.Settings;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Domain.Entities;
using Tars.Domain.Exceptions;
using Tars.Infrastructure.Security;
using Xunit;

namespace Tars.Api.Tests;

public sealed class VoiceSettingsTests
{
    private const string EnvKey = "sk_env_key_1111";
    private const string SavedKey = "sk_saved_key_2222";

    [Fact]
    public async Task Env_key_is_used_until_a_key_is_saved_and_clearing_falls_back_to_env()
    {
        var (svc, repo, _) = Create(EnvKey);

        var env = await svc.GetSettingsAsync();
        Assert.Equal("env", env.ApiKeySource);
        Assert.Equal("1111", env.ApiKeyLast4);

        var saved = await svc.SaveSettingsAsync(new VoiceSettingsUpdateDto { ApiKey = SavedKey });
        Assert.Equal("settings", saved.ApiKeySource);
        Assert.Equal("2222", saved.ApiKeyLast4);
        Assert.Equal(SavedKey, (await svc.GetRuntimeAsync()).ApiKey);
        Assert.DoesNotContain(SavedKey, repo.Row!.ApiKeyEnc!);

        var cleared = await svc.SaveSettingsAsync(new VoiceSettingsUpdateDto { ClearApiKey = true });
        Assert.Equal("env", cleared.ApiKeySource);
        Assert.Equal(EnvKey, (await svc.GetRuntimeAsync()).ApiKey);
    }

    [Fact]
    public async Task No_key_anywhere_means_voice_is_off()
    {
        var (svc, _, _) = Create("");
        var s = await svc.GetSettingsAsync();
        Assert.False(s.HasApiKey);
        Assert.Null(s.ApiKeySource);
        Assert.False((await svc.ValidateKeyAsync(null)).Valid);
    }

    [Fact]
    public async Task A_stored_key_that_cannot_be_decrypted_falls_back_to_env_and_is_flagged()
    {
        var (svc, repo, _) = Create(EnvKey);
        repo.Row = new AiProviderSetting { Provider = VoiceSettingsService.ProviderName, ApiKeyEnc = "not-a-protected-payload", ApiKeyLast4 = "9999" };

        var s = await svc.GetSettingsAsync();

        Assert.True(s.StoredKeyUnreadable);
        Assert.Equal("env", s.ApiKeySource);
        Assert.Equal(EnvKey, (await svc.GetRuntimeAsync()).ApiKey);
    }

    [Fact]
    public async Task Validation_marks_the_key_in_use_and_reports_elevenlabs_errors()
    {
        var (svc, _, tts) = Create(EnvKey);

        var ok = await svc.ValidateKeyAsync(null);
        Assert.True(ok.Valid);
        Assert.Equal(EnvKey, tts.LastKey);
        Assert.True((await svc.GetSettingsAsync()).IsValidated);

        tts.Fail = "ElevenLabs returned HTTP 401: Invalid API key";
        var bad = await svc.ValidateKeyAsync("sk_typo_0000");
        Assert.False(bad.Valid);
        Assert.Contains("Invalid API key", bad.Message);
        Assert.True((await svc.GetSettingsAsync()).IsValidated); // testing another key leaves the key in use alone
    }

    [Fact]
    public async Task Saving_requires_a_key_unless_clearing()
    {
        var (svc, _, _) = Create(EnvKey);
        await Assert.ThrowsAsync<DomainException>(() => svc.SaveSettingsAsync(new VoiceSettingsUpdateDto { ApiKey = "  " }));
    }

    private static (VoiceSettingsService, StubRepo, StubTts) Create(string envKey)
    {
        var repo = new StubRepo();
        var tts = new StubTts();
        var svc = new VoiceSettingsService(
            repo,
            DataProtectionProvider.Create("SupportAgent-tests"),
            tts,
            Options.Create(new ElevenLabsOptions { ApiKey = envKey }),
            NullLogger<VoiceSettingsService>.Instance);
        return (svc, repo, tts);
    }

    private sealed class StubRepo : IAiSettingsRepository
    {
        public AiProviderSetting? Row { get; set; }

        public Task<AiProviderSetting?> GetAsync(string provider = "Gemini") =>
            Task.FromResult(provider == VoiceSettingsService.ProviderName ? Row : null);

        public Task UpsertAsync(AiProviderSetting setting)
        {
            Row = setting;
            return Task.CompletedTask;
        }

        public Task UpdateValidationAsync(string provider, bool isValidated, DateTime? validatedAt) => throw new NotSupportedException();
    }

    private sealed class StubTts : IElevenLabsClient
    {
        public string? Fail { get; set; }
        public string? LastKey { get; private set; }

        public Task<SpeechWithTimestamps> SynthesizeAsync(string text, string apiKey, CancellationToken ct = default)
        {
            LastKey = apiKey;
            if (Fail is not null) throw new DomainException(Fail, 502);
            return Task.FromResult(new SpeechWithTimestamps("AAA", "audio/mpeg", null, null));
        }
    }
}
