using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tars.Application.Options;

namespace Tars.Infrastructure.External.Supabase;

public interface ISupabaseStorageService
{
    string FilesBucket { get; }
    string ImagesBucket { get; }
    bool IsConfigured { get; }

    Task UploadAsync(string bucket, string objectPath, byte[] content, string contentType, CancellationToken ct = default);
    Task<byte[]?> DownloadAsync(string bucket, string objectPath, CancellationToken ct = default);
    Task DeleteAsync(string bucket, IEnumerable<string> objectPaths, CancellationToken ct = default);
    Task DeleteObjectsAsync(IEnumerable<(string Bucket, string Path)> objects, CancellationToken ct = default);
    Task<bool> VerifyBucketAccessAsync(CancellationToken ct = default);
}

public sealed class SupabaseStorageService(
    IHttpClientFactory http,
    IOptions<SupabaseOptions> options,
    ILogger<SupabaseStorageService> log) : ISupabaseStorageService
{
    public const string HttpClientName = "supabase-storage";
    private const int DeleteBatchSize = 100;

    private readonly SupabaseOptions _o = options.Value;

    public string FilesBucket => _o.ResolvedFilesBucket;
    public string ImagesBucket => _o.ResolvedImagesBucket;
    public bool IsConfigured => _o.HasStorageConfig;

    public async Task UploadAsync(string bucket, string objectPath, byte[] content, string contentType, CancellationToken ct = default)
    {
        var (baseUrl, key) = RequireConfig();
        var client = http.CreateClient(HttpClientName);
        var url = $"{baseUrl}/storage/v1/object/{Uri.EscapeDataString(bucket)}/{EscapeObjectPath(objectPath)}";

        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        ApplyAuthHeaders(req, key);
        req.Headers.Add("x-upsert", "true");
        req.Content = new ByteArrayContent(content);
        req.Content.Headers.ContentType = new MediaTypeHeaderValue(string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);

        using var resp = await client.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Supabase Storage upload failed ({(int)resp.StatusCode}) for '{bucket}/{objectPath}': {Truncate(body, 280)}");
        }
    }

    public async Task<byte[]?> DownloadAsync(string bucket, string objectPath, CancellationToken ct = default)
    {
        var (baseUrl, key) = RequireConfig();
        var client = http.CreateClient(HttpClientName);
        var url = $"{baseUrl}/storage/v1/object/authenticated/{Uri.EscapeDataString(bucket)}/{EscapeObjectPath(objectPath)}";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        ApplyAuthHeaders(req, key);

        using var resp = await client.SendAsync(req, ct);
        if (resp.StatusCode == HttpStatusCode.NotFound || resp.StatusCode == HttpStatusCode.BadRequest)
        {
            var errBody = await resp.Content.ReadAsStringAsync(ct);
            if (resp.StatusCode == HttpStatusCode.NotFound || errBody.Contains("not_found", StringComparison.OrdinalIgnoreCase) || errBody.Contains("Object not found", StringComparison.OrdinalIgnoreCase))
                return null;
            throw new InvalidOperationException($"Supabase Storage download failed ({(int)resp.StatusCode}) for '{bucket}/{objectPath}': {Truncate(errBody, 280)}");
        }
        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Supabase Storage download failed ({(int)resp.StatusCode}) for '{bucket}/{objectPath}': {Truncate(body, 280)}");
        }

        return await resp.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task DeleteAsync(string bucket, IEnumerable<string> objectPaths, CancellationToken ct = default)
    {
        var paths = objectPaths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.Ordinal).ToList();
        if (paths.Count == 0 || !IsConfigured) return;

        var (baseUrl, key) = RequireConfig();
        var client = http.CreateClient(HttpClientName);
        var url = $"{baseUrl}/storage/v1/object/{Uri.EscapeDataString(bucket)}";

        for (var i = 0; i < paths.Count; i += DeleteBatchSize)
        {
            var batch = paths.Skip(i).Take(DeleteBatchSize).ToArray();
            using var req = new HttpRequestMessage(HttpMethod.Delete, url);
            ApplyAuthHeaders(req, key);
            var json = JsonSerializer.Serialize(new { prefixes = batch });
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");

            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(ct);
                log.LogWarning("Supabase Storage delete failed ({Status}) for bucket '{Bucket}': {Body}",
                    (int)resp.StatusCode, bucket, Truncate(body, 200));
            }
        }
    }

    public async Task DeleteObjectsAsync(IEnumerable<(string Bucket, string Path)> objects, CancellationToken ct = default)
    {
        foreach (var group in objects
                     .Where(x => !string.IsNullOrWhiteSpace(x.Bucket) && !string.IsNullOrWhiteSpace(x.Path))
                     .GroupBy(x => x.Bucket, StringComparer.Ordinal))
        {
            await DeleteAsync(group.Key, group.Select(x => x.Path), ct);
        }
    }

    public async Task<bool> VerifyBucketAccessAsync(CancellationToken ct = default)
    {
        if (!IsConfigured) return false;
        var (baseUrl, key) = RequireConfig();
        var client = http.CreateClient(HttpClientName);
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/storage/v1/bucket");
        ApplyAuthHeaders(req, key);

        using var resp = await client.SendAsync(req, ct);
        return resp.IsSuccessStatusCode;
    }

    public static string BuildDocumentObjectPath(int projectId, int moduleId, string fileName)
    {
        var hash = ShortSha256(fileName);
        var safe = SanitizeFileName(fileName);
        return $"projects/{projectId}/modules/{moduleId}/{hash}_{safe}";
    }

    public static string BuildImageObjectPath(int projectId, int moduleId, string documentName, int pageNumber, int figureOrder, string sha256, string contentType)
    {
        var docHash = ShortSha256(documentName);
        var ext = contentType.Contains("jpeg", StringComparison.OrdinalIgnoreCase) || contentType.Contains("jpg", StringComparison.OrdinalIgnoreCase)
            ? "jpg"
            : "png";
        var imgHash = sha256.Length >= 12 ? sha256[..12].ToLowerInvariant() : ShortSha256($"{pageNumber}:{figureOrder}");
        return $"projects/{projectId}/modules/{moduleId}/images/{docHash}/p{pageNumber}_f{figureOrder}_{imgHash}.{ext}";
    }

    private (string BaseUrl, string Key) RequireConfig()
    {
        var url = _o.ResolvedUrl;
        var key = _o.ResolvedServiceKey;
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException("Supabase Storage is not configured (connect it in Setup, or set SUPABASE_URL and SUPABASE_SERVICE_ROLE_KEY in .env).");
        return (url, key);
    }

    internal static void ApplyAuthHeaders(HttpRequestMessage req, string key)
    {
        req.Headers.Add("apikey", key);
        // Legacy JWT service_role keys require Authorization: Bearer <jwt>; sb_secret_ keys are translated by the Supabase gateway via apikey.
        if (!key.StartsWith("sb_", StringComparison.Ordinal))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
    }

    private static string EscapeObjectPath(string path) =>
        string.Join("/", path.TrimStart('/').Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString));

    private static string ShortSha256(string input) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)))[..12].ToLowerInvariant();

    private static string SanitizeFileName(string name)
    {
        var file = Path.GetFileName(name);
        if (string.IsNullOrWhiteSpace(file)) return "document.bin";
        var sb = new StringBuilder(file.Length);
        foreach (var ch in file)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_') sb.Append(ch);
            else sb.Append('_');
        }
        var res = sb.ToString().Trim('_');
        return res.Length == 0 ? "document.bin" : res.Length > 120 ? res[^120..] : res;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
