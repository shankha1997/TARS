using System.ComponentModel.DataAnnotations;

namespace Tars.Application.DTOs.Settings;

/// <summary>ElevenLabs settings for the UI. Never carries the key itself, only its last 4 characters.</summary>
public sealed record VoiceSettingsDto(
    bool HasApiKey,
    string? ApiKeySource,
    string? ApiKeyLast4,
    bool IsValidated,
    DateTime? LastValidatedAt,
    bool StoredKeyUnreadable,
    string VoiceId,
    string ModelId);

public sealed class VoiceSettingsUpdateDto
{
    [StringLength(300)] public string? ApiKey { get; set; }
    public bool ClearApiKey { get; set; }
}

public sealed class VoiceKeyValidateDto
{
    [StringLength(300)] public string? ApiKey { get; set; }
}

public sealed record VoiceKeyValidationResultDto(bool Valid, string Message, string? ApiKeyLast4, DateTime CheckedAt);

/// <summary>Key in use: Settings (decrypted) wins over ELEVENLABS_API_KEY. Source is "settings", "env" or null.</summary>
public sealed record VoiceRuntimeConfig(
    string ApiKey,
    string? Source,
    string? ApiKeyLast4,
    bool IsValidated,
    DateTime? LastValidatedAt,
    bool StoredKeyUnreadable)
{
    public bool HasApiKey => !string.IsNullOrWhiteSpace(ApiKey);
}
