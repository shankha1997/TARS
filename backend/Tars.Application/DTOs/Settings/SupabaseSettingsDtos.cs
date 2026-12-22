using System.ComponentModel.DataAnnotations;

namespace Tars.Application.DTOs.Settings;

/// <summary>Supabase connection for the UI. Never carries the secret key or the database password.</summary>
public sealed record SupabaseSettingsDto(bool Connected, string? Source, string? ProjectUrl, string? Host, string? KeyLast4);

public sealed class SupabaseConnectDto
{
    [Required, StringLength(300)] public string ProjectUrl { get; set; } = "";
    [Required, StringLength(2000)] public string SecretKey { get; set; } = "";
    [Required, StringLength(2000)] public string ConnectionString { get; set; } = "";
}

public sealed record SupabaseCheckResultDto(bool Valid, string Message, bool SchemaInstalled = false);
