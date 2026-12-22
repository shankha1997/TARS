using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;

namespace Tars.Infrastructure.Security;

public sealed record SupabaseConnection(string ProjectUrl, string SecretKey, string ConnectionString);

/// <summary>The Supabase connection saved from Setup. It cannot live in the database it opens, so it is an encrypted local file.</summary>
public sealed class SupabaseConnectionStore(string path, IDataProtectionProvider dataProtection, ILogger<SupabaseConnectionStore> log)
{
    private readonly IDataProtector _protector = dataProtection.CreateProtector("SupportAgent.SupabaseConnection.v1");

    public SupabaseConnection? Load()
    {
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<SupabaseConnection>(_protector.Unprotect(File.ReadAllText(path)));
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or IOException)
        {
            log.LogWarning("Could not read the saved Supabase connection ({Msg}); using .env if set.", ex.Message);
            return null;
        }
    }

    public void Save(SupabaseConnection connection)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Write beside it first, so a crash never leaves a half-written connection.
        File.WriteAllText(path + ".tmp", _protector.Protect(JsonSerializer.Serialize(connection)));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    public void Clear() => File.Delete(path);
}
