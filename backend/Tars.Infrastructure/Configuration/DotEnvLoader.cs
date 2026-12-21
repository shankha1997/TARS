using Microsoft.Extensions.Configuration;

namespace Tars.Infrastructure.Configuration;

/// <summary>
/// Zero-dependency .env file loader that maps TARS environment variables cleanly into IConfiguration
/// before strongly-typed options bind. Preserves existing OS environment variables and user-secrets precedence.
/// </summary>
public static class DotEnvLoader
{
    private static readonly IReadOnlyDictionary<string, string> KeyMap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["CONNECTION_STRING"] = "ConnectionStrings:DefaultConnection",
            ["SUPABASE_URL"] = "Supabase:Url",
            ["SUPABASE_SERVICE_ROLE_KEY"] = "Supabase:ServiceRoleKey",
            ["SUPABASE_PUBLISHABLE_KEY"] = "Supabase:PublishableKey",
            ["SUPABASE_FILES_BUCKET"] = "Supabase:FilesBucket",
            ["SUPABASE_IMAGES_BUCKET"] = "Supabase:ImagesBucket",
            ["SUPABASE_VECTOR_ENABLED"] = "Supabase:VectorEnabled",
            ["GEMINI_API_KEY"] = "Gemini:ApiKey",
            ["ELEVENLABS_API_KEY"] = "ElevenLabs:ApiKey",
            ["ELEVENLABS_VOICE_ID"] = "ElevenLabs:VoiceId",
            ["ELEVENLABS_MODEL_ID"] = "ElevenLabs:ModelId",
            ["APP_HMAC_SECRET"] = "App:HmacSecret"
        };

    public static void Load(IConfigurationBuilder configuration, string contentRootPath)
    {
        var files = DiscoverEnvFiles(contentRootPath);
        if (files.Count == 0) return;

        var mapped = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in files)
        {
            foreach (var (rawKey, value) in ParseFile(path))
            {
                if (string.IsNullOrWhiteSpace(value)) continue;

                // Populate OS env var only if not already defined externally so SupabaseOptions/process checks see it.
                if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(rawKey)))
                    Environment.SetEnvironmentVariable(rawKey, value);

                if (KeyMap.TryGetValue(rawKey, out var configKey))
                {
                    mapped[configKey] = value;
                }
                else
                {
                    var normalizedKey = rawKey.Replace("__", ":", StringComparison.Ordinal);
                    mapped[normalizedKey] = value;
                }
            }
        }

        if (mapped.Count > 0)
            configuration.AddInMemoryCollection(mapped);
    }

    public static IReadOnlyDictionary<string, string> ParseLines(IEnumerable<string> lines)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith("export ", StringComparison.OrdinalIgnoreCase))
                line = line[7..].TrimStart();

            var eq = line.IndexOf('=');
            if (eq <= 0) continue;

            var key = line[..eq].Trim();
            if (key.Length == 0) continue;

            var val = line[(eq + 1)..].Trim();
            val = Unquote(val);
            result[key] = val;
        }
        return result;
    }

    private static IReadOnlyDictionary<string, string> ParseFile(string path) =>
        ParseLines(File.ReadAllLines(path));

    private static string Unquote(string value)
    {
        if (value.Length >= 2)
        {
            if (value[0] == '"' && value[^1] == '"')
            {
                // Preserve Windows instance backslashes like Server=localhost\SQLEXPRESS inside double quotes.
                return value[1..^1]
                    .Replace("\\\"", "\"", StringComparison.Ordinal)
                    .Replace("\\n", "\n", StringComparison.Ordinal)
                    .Replace("\\r", "\r", StringComparison.Ordinal);
            }
            if (value[0] == '\'' && value[^1] == '\'')
                return value[1..^1];
        }

        var commentIdx = value.IndexOf(" #", StringComparison.Ordinal);
        return commentIdx >= 0 ? value[..commentIdx].TrimEnd() : value;
    }

    private static List<string> DiscoverEnvFiles(string contentRootPath)
    {
        var candidates = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            var full = Path.Combine(dir, ".env");
            if (File.Exists(full) && seen.Add(Path.GetFullPath(full)))
                candidates.Add(Path.GetFullPath(full));
        }

        // Load ancestor .env first (repo root), then contentRoot/.env so project-local .env wins if both exist.
        var ancestors = new List<string>();
        var cur = new DirectoryInfo(contentRootPath);
        for (var depth = 0; cur is not null && depth < 5; depth++, cur = cur.Parent)
            ancestors.Add(cur.FullName);
        ancestors.Reverse();
        foreach (var dir in ancestors) TryAdd(dir);
        TryAdd(Directory.GetCurrentDirectory());

        return candidates;
    }
}
