using System.Text;
using System.Text.Json;
using Npgsql;
using Tars.Domain.Exceptions;

namespace Tars.Infrastructure.External.Supabase;

/// <summary>Turns what people copy from the Supabase dashboard into values the clients accept, or says what is wrong.</summary>
public static class SupabaseConnectionInput
{
    public static string NormalizeProjectUrl(string value)
    {
        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) ||
            !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
            throw new DomainException("The project URL should look like https://your-project.supabase.co.");
        return uri.GetLeftPart(UriPartial.Authority);
    }

    /// <summary>Accepts Npgsql "Host=…;" strings and the postgresql:// URI Supabase shows, including unescaped passwords.</summary>
    public static string NormalizeConnectionString(string value)
    {
        value = value.Trim();
        if (value.Contains("[YOUR-PASSWORD]", StringComparison.OrdinalIgnoreCase))
            throw new DomainException("Replace [YOUR-PASSWORD] in the connection string with your database password.");

        var scheme = value.IndexOf("://", StringComparison.Ordinal);
        if (scheme > 0 && value[..scheme].ToLowerInvariant() is "postgres" or "postgresql")
            return FromUri(value[(scheme + 3)..]);

        try
        {
            var csb = new NpgsqlConnectionStringBuilder(value);
            if (!string.IsNullOrWhiteSpace(csb.Host)) return value;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
        }
        throw BadConnectionString();
    }

    /// <summary>Null when the key can manage storage; otherwise why it cannot.</summary>
    public static string? KeyProblem(string key)
    {
        const string useSecret = "Use the secret key (sb_secret_… or the legacy service_role key) from Project Settings → API Keys.";
        if (key.StartsWith("sb_publishable_", StringComparison.Ordinal))
            return "That is the publishable key. " + useSecret;
        if (key.StartsWith("sb_secret_", StringComparison.Ordinal)) return null;
        return JwtRole(key) switch
        {
            "service_role" => null,
            null => "That does not look like a Supabase API key. " + useSecret,
            var role => $"That is the {role} key. {useSecret}"
        };
    }

    private static string FromUri(string rest)
    {
        // Split by hand: Uri rejects or misreads passwords that contain '#', '/', '?' or '@' unescaped.
        var at = rest.LastIndexOf('@');
        var colon = rest.IndexOf(':');
        if (at < 0 || colon < 0 || colon > at) throw BadConnectionString();

        var address = rest[(at + 1)..].Split('?')[0].Split('/', 2);
        var hostPort = address[0].Split(':', 2);
        var port = 5432;
        if (hostPort[0].Length == 0 || (hostPort.Length == 2 && !int.TryParse(hostPort[1], out port))) throw BadConnectionString();

        return new NpgsqlConnectionStringBuilder
        {
            Host = hostPort[0],
            Port = port,
            Database = address.Length == 2 && address[1].Length > 0 ? address[1] : "postgres",
            Username = Uri.UnescapeDataString(rest[..colon]),
            Password = Uri.UnescapeDataString(rest[(colon + 1)..at]),
            SslMode = SslMode.Prefer
        }.ConnectionString;
    }

    private static string? JwtRole(string key)
    {
        var parts = key.Split('.');
        if (parts.Length != 3) return null;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            return doc.RootElement.GetProperty("role").GetString();
        }
        catch (Exception ex) when (ex is FormatException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private static DomainException BadConnectionString() => new(
        "The connection string should look like postgresql://postgres.your-project:password@host:5432/postgres. Copy it from Connect → Session pooler in Supabase.");
}
