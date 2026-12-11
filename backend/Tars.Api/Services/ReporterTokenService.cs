using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Tars.Api.Models;

namespace Tars.Api.Services;

/// Encrypts the reporter's HRMS JWT at rest (ASP.NET Core Data Protection), reads its expiry,
/// and rebuilds a ReporterSession for Playwright. The token is never logged or returned by the API.
public sealed class ReporterTokenService(IDataProtectionProvider provider, ILogger<ReporterTokenService> log)
{
    private readonly IDataProtector _protector = provider.CreateProtector("SupportAgent.ReporterToken.v1");
    private static readonly TimeSpan Skew = TimeSpan.FromSeconds(30);
    public static readonly string[] Storages = ["localStorage", "sessionStorage", "header"];

    // Same caps as the HRMS widget (spec user-journey-and-full-storage AC-2).
    private const int MaxValueChars = 1_000_000, MaxSnapshotChars = 4_000_000;

    /// Encrypted payload: token plus an optional copy of the HRMS web storage.
    private sealed record Bundle(string T, Dictionary<string, string>? Ls, Dictionary<string, string>? Ss);

    /// Normalises the token (falling back to the token the HRMS itself sent in its captured API calls),
    /// encrypts it with the storage snapshot and applies it to the ticket. Expired tokens are not stored.
    public string? Attach(SupportTicket t, string? rawToken, string? storageKey, string? storage,
                          StorageSnapshotDto? snapshot = null, IEnumerable<RecentApiCallDto>? calls = null)
    {
        var token = Normalize(rawToken);
        var source = "widget";
        if (token is null && calls != null && ExtractTokenFromCalls(calls) is { } fromCalls) { token = fromCalls; source = "captured API call"; }
        if (token is null && FindTokenInSnapshot(snapshot) is { } fromStorage)
        {
            token = fromStorage.Token; source = "storage snapshot";
            if (string.IsNullOrWhiteSpace(storageKey)) { storageKey = fromStorage.Key; storage = fromStorage.Storage; }
        }
        if (token is null) return null;
        var exp = ReadExpiry(token);
        if (exp is { } e && e <= DateTime.UtcNow) return "Reporter token was already expired and was not stored.";

        var ls = Cap(snapshot?.LocalStorage);
        var ss = Cap(snapshot?.SessionStorage);
        // Find where the token lives if the widget didn't say (so the SPA sees it on boot).
        if (string.IsNullOrWhiteSpace(storageKey))
        {
            var hit = ls?.FirstOrDefault(kv => kv.Value.Contains(token)).Key;
            if (hit != null) { storageKey = hit; storage = "localStorage"; }
            else if ((hit = ss?.FirstOrDefault(kv => kv.Value.Contains(token)).Key) != null) { storageKey = hit; storage = "sessionStorage"; }
        }

        t.ReporterAuthTokenEnc = _protector.Protect(JsonSerializer.Serialize(new Bundle(token, ls, ss)));
        t.ReporterAuthTokenKey = string.IsNullOrWhiteSpace(storageKey) ? null : storageKey.Trim();
        var chosen = Storages.FirstOrDefault(s => s.Equals(storage?.Trim(), StringComparison.OrdinalIgnoreCase));
        t.ReporterAuthTokenStorage = t.ReporterAuthTokenKey is null ? "header" : chosen is null or "header" ? "localStorage" : chosen;
        t.ReporterAuthTokenExpiresAt = exp;
        log.LogInformation("Reporter session stored for ticket (token from {Source}; storage {Storage}{Key}; snapshot {Ls}/{Ss} keys)",
            source, t.ReporterAuthTokenStorage, t.ReporterAuthTokenKey is null ? "" : $" '{t.ReporterAuthTokenKey}'", ls?.Count ?? 0, ss?.Count ?? 0);
        return null;
    }

    private static Dictionary<string, string>? Cap(Dictionary<string, string>? src)
    {
        if (src is null || src.Count == 0) return null;
        var result = new Dictionary<string, string>();
        var total = 0;
        foreach (var (k, v) in src)
        {
            if (string.IsNullOrEmpty(k) || v is null || v.Length > MaxValueChars || total + v.Length > MaxSnapshotChars) continue;
            result[k] = v;
            total += v.Length;
        }
        return result.Count == 0 ? null : result;
    }

    /// Finds the reporter's email in their stored HRMS profile (e.g. localStorage "user" → {"email": "…"}) when the
    /// widget did not send one. Prefers keys/properties that mention "mail".
    public static string? FindEmailInSnapshot(StorageSnapshotDto? snapshot)
    {
        if (snapshot is null) return null;
        var values = (snapshot.LocalStorage ?? new()).Concat(snapshot.SessionStorage ?? new());
        string? fallback = null;
        foreach (var (key, value) in values)
        {
            if (string.IsNullOrEmpty(value) || !value.Contains('@')) continue;
            var named = Regex.Match(value, "\"[^\"]*mail[^\"]*\"\\s*:\\s*\"([A-Za-z0-9._%+'-]+@[A-Za-z0-9.-]+\\.[A-Za-z]{2,})\"", RegexOptions.IgnoreCase);
            if (named.Success) return named.Groups[1].Value;
            if (key.Contains("mail", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(value.Trim('"'), @"^[^@\s]+@[^@\s]+\.[A-Za-z]{2,}$"))
                return value.Trim('"');
            fallback ??= Regex.Match(value, @"[A-Za-z0-9._%+'-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}") is { Success: true } any ? any.Value : null;
        }
        return fallback;
    }

    private static readonly Regex JwtInValueRx = new(@"eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_\-|@%=.]*", RegexOptions.Compiled);
    private static readonly Regex TokenKeyRx = new(@"token|auth|jwt|session", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// When neither the widget nor the captured calls gave a token: a storage entry whose key looks like a token key
    /// (token/auth/jwt/session) and whose value is, or wraps, a JWT. The whole raw value is kept when it is the JWT
    /// with an app suffix (e.g. "eyJ…|@|abc"), because that is what the HRMS sends in its header.
    public static (string Token, string Key, string Storage)? FindTokenInSnapshot(StorageSnapshotDto? snapshot)
    {
        if (snapshot is null) return null;
        foreach (var (store, dict) in new[] { ("localStorage", snapshot.LocalStorage), ("sessionStorage", snapshot.SessionStorage) })
        {
            if (dict is null) continue;
            foreach (var (key, value) in dict.OrderByDescending(kv => TokenKeyRx.IsMatch(kv.Key)))
            {
                if (string.IsNullOrEmpty(value) || !TokenKeyRx.IsMatch(key)) continue;
                var raw = value.Trim().Trim('"');
                var token = raw.StartsWith("eyJ", StringComparison.Ordinal) && !raw.Contains(' ') ? Normalize(raw)
                          : JwtInValueRx.Match(raw) is { Success: true } m ? Normalize(m.Value) : null;
                if (token != null) return (token, key, store);
            }
        }
        return null;
    }

    /// Reads the token from the HRMS's own captured requests (e.g. "AuthToken: xyz" or "Authorization: Bearer xyz").
    private static string? ExtractTokenFromCalls(IEnumerable<RecentApiCallDto> calls)
    {
        foreach (var c in calls.Reverse())
        {
            if (string.IsNullOrEmpty(c.Curl)) continue;
            foreach (Match m in Regex.Matches(c.Curl, @"-H '([^':]+):\s?([^']*)'"))
            {
                var name = m.Groups[1].Value.Trim().ToLowerInvariant();
                if (!KnownAuthHeaders.Contains(name)) continue;
                var value = Normalize(m.Groups[2].Value);
                if (value != null && !value.Contains("MASKED") && value is not ("null" or "undefined")) return value;
            }
        }
        return null;
    }

    public static bool IsUsable(SupportTicket t) =>
        !string.IsNullOrEmpty(t.ReporterAuthTokenEnc) && (t.ReporterAuthTokenExpiresAt is null || t.ReporterAuthTokenExpiresAt > DateTime.UtcNow.Add(Skew));

    /// Builds the runtime session, or null with a human-readable reason.
    public (ReporterSession? Session, string? Note) BuildSession(SupportTicket t, Project p)
    {
        if (string.IsNullOrEmpty(t.ReporterAuthTokenEnc)) return (null, null);
        if (!IsUsable(t)) return (null, $"Reporter session expired at {t.ReporterAuthTokenExpiresAt:u}; using project test login instead.");
        string token;
        Dictionary<string, string>? ls = null, ss = null;
        try
        {
            var plain = _protector.Unprotect(t.ReporterAuthTokenEnc);
            if (plain.StartsWith("{\"T\"", StringComparison.Ordinal) && JsonSerializer.Deserialize<Bundle>(plain) is { } b)
            { token = b.T; ls = b.Ls; ss = b.Ss; }
            else token = plain;   // tokens stored before snapshots existed
        }
        catch (Exception ex)
        {
            log.LogWarning("Could not decrypt reporter token for {Code}: {Msg}", t.TicketCode, ex.Message);
            return (null, "Reporter session could not be decrypted (data-protection keys changed); using project test login instead.");
        }

        var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddHost(string? url) { if (Uri.TryCreate(url, UriKind.Absolute, out var u)) hosts.Add(u.Host); }
        AddHost(p.BaseUrl);
        AddHost(t.PageUrl);
        var calls = new List<RecentApiCallDto>();
        try
        {
            if (!string.IsNullOrEmpty(t.RecentApiCallsJson))
                calls = JsonSerializer.Deserialize<List<RecentApiCallDto>>(t.RecentApiCallsJson, JsonDefaults.Web) ?? new();
        }
        catch { /* ignore malformed history */ }
        foreach (var c in calls) AddHost(c.Url);

        var (headerName, headerPrefix, learned) = DetectAuthHeader(calls, token);
        // Without evidence of how the HRMS sends its token, don't guess a header when the app can read the token
        // from storage itself — that would send the token in a header the HRMS never uses.
        if (!learned && t.ReporterAuthTokenKey != null) headerName = "";
        return (new ReporterSession(token, t.ReporterAuthTokenKey, t.ReporterAuthTokenStorage ?? "header", hosts, t.ReporterAuthTokenExpiresAt,
                                    headerName, headerPrefix, ls, ss), null);
    }

    private static readonly string[] KnownAuthHeaders = ["authorization", "authtoken", "auth-token", "x-auth-token", "x-access-token", "access-token", "token", "x-token"];

    /// Learns how the HRMS sends its token from the captured cURLs: the header whose value contains the token
    /// (keeping any prefix such as "Bearer "), else the first known auth header name, else Authorization: Bearer.
    /// Learned = false when the result is only the default guess.
    public static (string Name, string Prefix, bool Learned) DetectAuthHeader(IEnumerable<RecentApiCallDto> calls, string token)
    {
        var headers = calls.Where(c => !string.IsNullOrEmpty(c.Curl))
            .SelectMany(c => Regex.Matches(c.Curl!, @"-H '([^':]+):\s?([^']*)'").Select(m => (Name: m.Groups[1].Value.Trim(), Value: m.Groups[2].Value.Trim())))
            .ToList();
        foreach (var (name, value) in headers)
        {
            if (value == token) return (name, "", true);
            if (value.EndsWith(token, StringComparison.Ordinal)) return (name, value[..^token.Length], true);
        }
        var known = headers.FirstOrDefault(h => KnownAuthHeaders.Contains(h.Name.ToLowerInvariant()));
        if (known.Name != null)
            return known.Name.Equals("authorization", StringComparison.OrdinalIgnoreCase) ? (known.Name, "Bearer ", true) : (known.Name, "", true);
        return ("Authorization", "Bearer ", false);
    }

    public static void Clear(SupportTicket t)
    {
        t.ReporterAuthTokenEnc = null;
        t.ReporterAuthTokenKey = null;
        t.ReporterAuthTokenStorage = null;
        t.ReporterAuthTokenExpiresAt = null;
    }

    private static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var v = raw.Trim().Trim('"');
        v = Regex.Replace(v, @"^Bearer\s+", "", RegexOptions.IgnoreCase).Trim();
        return v.Length is < 10 or > 16000 ? null : v;
    }

    /// Reads the JWT 'exp' claim without validating the signature (expiry hint only).
    public static DateTime? ReadExpiry(string token)
    {
        var parts = token.Split('.');
        if (parts.Length < 2) return null;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            return doc.RootElement.TryGetProperty("exp", out var exp) && exp.TryGetInt64(out var secs)
                ? DateTimeOffset.FromUnixTimeSeconds(secs).UtcDateTime
                : null;
        }
        catch { return null; }
    }

    /// Replaces bearer/JWT values in a captured cURL (used when App:MaskAuthHeadersInCurl=true).
    public static string? MaskCurl(string? curl) => curl is null ? null
        : Regex.Replace(curl, @"(?i)(-H '(authorization|cookie|x-api-key|x-xsrf-token):\s*)([^']*)'", "$1***MASKED***'");
}
