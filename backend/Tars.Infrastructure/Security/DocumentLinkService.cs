using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Domain.Enums;

namespace Tars.Infrastructure.Security;

public sealed class DocumentLinkService : IDocumentLinkService
{
    public static readonly TimeSpan Lifetime = DocumentLinkDefaults.Lifetime;
    public static readonly TimeSpan ImageLifetime = DocumentLinkDefaults.ImageLifetime;
    private readonly byte[] _key;
    private readonly byte[] _imageKey;
    private readonly string _apiBase;

    public DocumentLinkService(IOptions<AppOptions> app) : this(app.Value.HmacSecret, app.Value.Api) { }

    public DocumentLinkService(string secret, string apiBase)
    {
        _key = SHA256.HashData(Encoding.UTF8.GetBytes("tars.document-link.v1|" + secret));
        _imageKey = SHA256.HashData(Encoding.UTF8.GetBytes("tars.doc-image.v1|" + secret));
        _apiBase = apiBase.TrimEnd('/');
    }

    public string CreateToken(int projectId, int moduleId, string fileName, DateTimeOffset expiresAt) =>
        Sign($"v1|{projectId}|{moduleId}|{expiresAt.ToUnixTimeSeconds()}|{fileName}", _key);

    public string CreateUrl(int projectId, int moduleId, string fileName, DateTimeOffset expiresAt) =>
        $"{_apiBase}/api/v1/documents/{CreateToken(projectId, moduleId, fileName, expiresAt)}";

    public TokenCheckStatus Verify(string? token, DateTimeOffset now, out DocumentLink? link)
    {
        link = null;
        if (!TryVerifySignature(token, _key, out var raw)) return TokenCheckStatus.Invalid;
        var f = raw.Split('|', 5);
        if (f.Length != 5 || f[0] != "v1" || !int.TryParse(f[1], out var p) || !int.TryParse(f[2], out var m) || !long.TryParse(f[3], out var exp) || f[4].Length == 0)
            return TokenCheckStatus.Invalid;
        link = new DocumentLink(p, m, f[4], DateTimeOffset.FromUnixTimeSeconds(exp));
        return now > link.ExpiresAt ? TokenCheckStatus.Expired : TokenCheckStatus.Valid;
    }

    public string CreateImageToken(int projectId, int moduleId, int imageId, DateTimeOffset? expiresAt = null)
    {
        var exp = (expiresAt ?? DateTimeOffset.UtcNow + ImageLifetime).ToUnixTimeSeconds();
        return Sign($"img1|{projectId}|{moduleId}|{imageId}|{exp}", _imageKey);
    }

    public string CreateImageUrl(int projectId, int moduleId, int imageId, DateTimeOffset? expiresAt = null) =>
        $"{_apiBase}/api/v1/doc-images/{CreateImageToken(projectId, moduleId, imageId, expiresAt)}";

    public TokenCheckStatus VerifyImageToken(string? token, out DocumentImageLink? link) =>
        VerifyImageToken(token, DateTimeOffset.UtcNow, out link);

    public TokenCheckStatus VerifyImageToken(string? token, DateTimeOffset now, out DocumentImageLink? link)
    {
        link = null;
        if (!TryVerifySignature(token, _imageKey, out var raw)) return TokenCheckStatus.Invalid;
        var f = raw.Split('|', 5);
        if (f.Length != 5 || f[0] != "img1" || !int.TryParse(f[1], out var p) || !int.TryParse(f[2], out var m)
            || !int.TryParse(f[3], out var id) || id <= 0 || !long.TryParse(f[4], out var exp))
            return TokenCheckStatus.Invalid;
        link = new DocumentImageLink(p, m, id, DateTimeOffset.FromUnixTimeSeconds(exp));
        return now > link.ExpiresAt ? TokenCheckStatus.Expired : TokenCheckStatus.Valid;
    }

    private static string Sign(string payload, byte[] key)
    {
        var bytes = Encoding.UTF8.GetBytes(payload);
        return $"{B64(bytes)}.{B64(HMACSHA256.HashData(key, bytes))}";
    }

    private static bool TryVerifySignature(string? token, byte[] key, out string payloadText)
    {
        payloadText = "";
        var parts = (token ?? "").Split('.');
        if (parts.Length != 2) return false;
        byte[] payload, sig;
        try { payload = FromB64(parts[0]); sig = FromB64(parts[1]); }
        catch (FormatException) { return false; }
        if (!CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(key, payload), sig)) return false;
        payloadText = Encoding.UTF8.GetString(payload);
        return true;
    }

    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromB64(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }
}
