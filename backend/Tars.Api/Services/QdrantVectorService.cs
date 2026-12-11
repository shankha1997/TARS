using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Tars.Api.Models;

namespace Tars.Api.Services;

public sealed record QdrantChunkPoint(
    ulong Id,
    float[] MockVector,
    float[]? GeminiVector,
    int ProjectId,
    int ModuleId,
    string ModuleName,
    string DocumentName,
    string SectionTitle,
    string SectionFamily,
    int ChunkIndex,
    int? StartPage,
    int? EndPage,
    bool HasGemini,
    IReadOnlyList<int>? ImageIds = null);

public sealed record QdrantScoredPoint(
    int ChunkId,
    double Score,
    int ProjectId,
    int ModuleId,
    string ModuleName,
    string DocumentName,
    string? SectionTitle,
    string SectionFamily,
    int ChunkIndex,
    int? StartPage,
    int? EndPage,
    bool HasGemini,
    IReadOnlyList<int>? ImageIds = null);

/// Encapsulates all Qdrant REST API operations using the named HttpClient("qdrant").
public sealed class QdrantVectorService(
    IHttpClientFactory http,
    IOptions<QdrantOptions> options,
    IOptions<GeminiOptions> geminiOptions,
    ILogger<QdrantVectorService> log)
{
    public const string HttpClientName = "qdrant";
    public const string GeminiVectorName = "gemini";
    public const string MockVectorName = "mock";
    private const int UpsertBatchSize = 100;

    private readonly QdrantOptions _o = options.Value;
    private readonly GeminiOptions _gemini = geminiOptions.Value;
    private readonly SemaphoreSlim _ensureLock = new(1, 1);
    private volatile bool _collectionEnsured;

    public bool IsEnabled => _o.Enabled;

    public static string SectionFamilyOf(string? sectionTitle) =>
        string.IsNullOrWhiteSpace(sectionTitle) ? "" : sectionTitle.Split(" › ")[0];

    public async Task EnsureCollectionIfNeededAsync(CancellationToken ct = default)
    {
        if (_collectionEnsured) return;
        await _ensureLock.WaitAsync(ct);
        try
        {
            if (!_collectionEnsured) await EnsureCollectionAsync(ct);
        }
        finally { _ensureLock.Release(); }
    }

    public async Task EnsureCollectionAsync(CancellationToken ct = default)
    {
        var col = CollectionPath();
        var (status, _) = await SendRawAsync(HttpMethod.Get, col, null, ct);
        if (status == HttpStatusCode.NotFound)
        {
            var geminiSize = _gemini.EmbeddingDimensions > 0 ? _gemini.EmbeddingDimensions : 768;
            var createBody = new
            {
                vectors = new Dictionary<string, object>
                {
                    [GeminiVectorName] = new { size = geminiSize, distance = "Cosine" },
                    [MockVectorName] = new { size = GeminiClientService.MockDimensions, distance = "Cosine" }
                }
            };
            var (putStatus, putErr) = await SendRawAsync(HttpMethod.Put, col, createBody, ct);
            if (putStatus != HttpStatusCode.Conflict && (int)putStatus is < 200 or >= 300)
                throw new HttpRequestException($"Qdrant PUT {col} -> HTTP {(int)putStatus}: {Trunc(putErr, 300)}");
            log.LogInformation("Created Qdrant collection '{Collection}' ({Gemini}d gemini + {Mock}d mock)", _o.CollectionName, geminiSize, GeminiClientService.MockDimensions);
        }
        else if ((int)status is < 200 or >= 300)
        {
            throw new HttpRequestException($"Qdrant GET {col} -> HTTP {(int)status}");
        }

        // Payload indexes are idempotent in Qdrant and accelerate filtered search/deletes.
        (string Field, string Schema)[] indexes =
        [
            ("projectId", "integer"),
            ("moduleId", "integer"),
            ("documentName", "keyword"),
            ("sectionFamily", "keyword")
        ];
        foreach (var (field, schema) in indexes)
            await SendJsonAsync(HttpMethod.Put, $"{col}/index?wait=true", new { field_name = field, field_schema = schema }, ct);

        _collectionEnsured = true;
    }

    public async Task UpsertPointsAsync(IReadOnlyList<QdrantChunkPoint> points, CancellationToken ct = default)
    {
        if (points.Count == 0) return;
        var path = $"{CollectionPath()}/points?wait=true";
        foreach (var batch in points.Chunk(UpsertBatchSize))
        {
            var body = new
            {
                points = batch.Select(p =>
                {
                    var vectors = new Dictionary<string, float[]>(2)
                    {
                        [MockVectorName] = p.MockVector
                    };
                    if (p.GeminiVector is { Length: > 0 })
                        vectors[GeminiVectorName] = p.GeminiVector;
                    return new
                    {
                        id = p.Id,
                        vector = vectors,
                        payload = new
                        {
                            projectId = p.ProjectId,
                            moduleId = p.ModuleId,
                            moduleName = p.ModuleName,
                            documentName = p.DocumentName,
                            sectionTitle = p.SectionTitle,
                            sectionFamily = p.SectionFamily,
                            chunkIndex = p.ChunkIndex,
                            startPage = p.StartPage,
                            endPage = p.EndPage,
                            hasGemini = p.HasGemini,
                            imageIds = p.ImageIds is { Count: > 0 } ? p.ImageIds : null
                        }
                    };
                })
            };
            await SendJsonAsync(HttpMethod.Put, path, body, ct);
        }
    }

    public Task<List<QdrantScoredPoint>> QueryAsync(
        float[] vector, string vectorName, int? projectId, int? moduleId, int limit, CancellationToken ct = default) =>
        QueryAsync(vector, vectorName, projectId, moduleId, limit, hasGemini: null, ct);

    public async Task<List<QdrantScoredPoint>> QueryAsync(
        float[] vector, string vectorName, int? projectId, int? moduleId, int limit, bool? hasGemini, CancellationToken ct = default)
    {
        var must = new List<FilterCondition>(3);
        if (projectId is int pid) must.Add(Cond("projectId", pid));
        if (moduleId is int mid) must.Add(Cond("moduleId", mid));
        if (hasGemini is bool hg) must.Add(Cond("hasGemini", hg));

        var body = new
        {
            query = vector,
            @using = vectorName,
            filter = must.Count > 0 ? new { must } : null,
            limit = Math.Max(1, limit),
            with_payload = true
        };
        var json = await SendJsonAsync(HttpMethod.Post, $"{CollectionPath()}/points/query", body, ct);
        var resultNode = json?["result"];
        var pts = resultNode is JsonObject obj ? obj["points"]?.AsArray() : resultNode as JsonArray;
        if (pts is null) return [];

        var hits = new List<QdrantScoredPoint>(pts.Count);
        foreach (var node in pts)
        {
            if (node is null) continue;
            if (node["id"] is not JsonValue idNode || !idNode.TryGetValue<ulong>(out var idVal) || idVal == 0 || idVal > int.MaxValue) continue;
            var score = node["score"]?.GetValue<double>() ?? 0;
            var p = node["payload"];
            hits.Add(new QdrantScoredPoint(
                ChunkId: (int)idVal,
                Score: score,
                ProjectId: ReadInt(p?["projectId"]) ?? 0,
                ModuleId: ReadInt(p?["moduleId"]) ?? 0,
                ModuleName: p?["moduleName"]?.GetValue<string>() ?? "",
                DocumentName: p?["documentName"]?.GetValue<string>() ?? "",
                SectionTitle: p?["sectionTitle"]?.GetValue<string>(),
                SectionFamily: p?["sectionFamily"]?.GetValue<string>() ?? "",
                ChunkIndex: ReadInt(p?["chunkIndex"]) ?? 0,
                StartPage: ReadInt(p?["startPage"]),
                EndPage: ReadInt(p?["endPage"]),
                HasGemini: p?["hasGemini"] is JsonValue bv && bv.TryGetValue<bool>(out var b) && b,
                ImageIds: ReadIntArray(p?["imageIds"])));
        }
        return hits;
    }

    public Task DeleteByDocumentAsync(int moduleId, string documentName, CancellationToken ct = default) =>
        DeleteByFilterAsync([Cond("moduleId", moduleId), Cond("documentName", documentName)], ct);

    public Task DeleteByModuleAsync(int moduleId, CancellationToken ct = default) =>
        DeleteByFilterAsync([Cond("moduleId", moduleId)], ct);

    public Task DeleteByProjectAsync(int projectId, CancellationToken ct = default) =>
        DeleteByFilterAsync([Cond("projectId", projectId)], ct);

    public Task UpdateModuleNameAsync(int moduleId, string newModuleName, CancellationToken ct = default) =>
        SendJsonAsync(HttpMethod.Post, $"{CollectionPath()}/points/payload?wait=true", new
        {
            payload = new { moduleName = newModuleName },
            filter = new { must = new[] { Cond("moduleId", moduleId) } }
        }, ct);

    public async Task<long> CountAsync(CancellationToken ct = default)
    {
        var json = await SendJsonAsync(HttpMethod.Post, $"{CollectionPath()}/points/count", new { exact = true }, ct);
        return json?["result"]?["count"]?.GetValue<long>() ?? 0;
    }

    /// Reads stored Gemini vectors for one document's chunks from Qdrant (used on re-upload to avoid re-embedding unchanged chunks).
    public async Task<Dictionary<int, float[]>> GetDocumentGeminiVectorsAsync(int moduleId, string documentName, CancellationToken ct = default)
    {
        var vectors = new Dictionary<int, float[]>();
        JsonNode? offset = null;
        var path = $"{CollectionPath()}/points/scroll";
        var filter = new
        {
            must = new[]
            {
                Cond("moduleId", moduleId),
                Cond("documentName", documentName),
                Cond("hasGemini", true)
            }
        };

        while (true)
        {
            var body = new
            {
                filter,
                limit = UpsertBatchSize,
                offset,
                with_payload = false,
                with_vector = new[] { GeminiVectorName }
            };
            var json = await SendJsonAsync(HttpMethod.Post, path, body, ct);
            var pts = json?["result"]?["points"]?.AsArray();
            if (pts is null || pts.Count == 0) break;

            foreach (var node in pts)
            {
                if (node is null) continue;
                if (node["id"] is not JsonValue idNode || !idNode.TryGetValue<ulong>(out var idVal) || idVal == 0 || idVal > int.MaxValue) continue;
                var arr = node["vector"]?[GeminiVectorName]?.AsArray();
                if (arr is null || arr.Count == 0) continue;
                var vec = new float[arr.Count];
                for (var i = 0; i < arr.Count; i++) vec[i] = arr[i]?.GetValue<float>() ?? 0f;
                vectors[(int)idVal] = vec;
            }

            var next = json?["result"]?["next_page_offset"];
            if (next is null || next.GetValueKind() == JsonValueKind.Null) break;
            offset = next.DeepClone();
        }
        return vectors;
    }

    private Task DeleteByFilterAsync(IReadOnlyList<FilterCondition> must, CancellationToken ct) =>
        SendJsonAsync(HttpMethod.Post, $"{CollectionPath()}/points/delete?wait=true", new { filter = new { must } }, ct);

    private string CollectionPath() => $"collections/{Uri.EscapeDataString(_o.CollectionName)}";

    private async Task<JsonNode?> SendJsonAsync(HttpMethod method, string relativePath, object? body, CancellationToken ct)
    {
        var (status, txt) = await SendRawAsync(method, relativePath, body, ct);
        if ((int)status is < 200 or >= 300)
            throw new HttpRequestException($"Qdrant {method} {relativePath} -> HTTP {(int)status}: {Trunc(txt, 300)}");
        return string.IsNullOrWhiteSpace(txt) ? null : JsonNode.Parse(txt);
    }

    private async Task<(HttpStatusCode Status, string Body)> SendRawAsync(HttpMethod method, string relativePath, object? body, CancellationToken ct)
    {
        var client = http.CreateClient(HttpClientName);
        var uri = BuildUri(client.BaseAddress, relativePath);
        using var req = new HttpRequestMessage(method, uri);
        if (!string.IsNullOrWhiteSpace(_o.ApiKey) && !client.DefaultRequestHeaders.Contains("api-key"))
            req.Headers.Add("api-key", _o.ApiKey);
        if (body is not null)
            req.Content = JsonContent.Create(body, options: JsonDefaults.Web);

        using var res = await client.SendAsync(req, ct);
        var txt = await res.Content.ReadAsStringAsync(ct);
        return (res.StatusCode, txt);
    }

    private Uri BuildUri(Uri? baseAddress, string relativePath)
    {
        var root = (baseAddress?.AbsoluteUri ?? _o.BaseUrl).TrimEnd('/') + "/";
        return new Uri(new Uri(root), relativePath.TrimStart('/'));
    }

    private static int? ReadInt(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

    private static List<int>? ReadIntArray(JsonNode? node)
    {
        if (node is not JsonArray arr || arr.Count == 0) return null;
        var list = new List<int>(arr.Count);
        foreach (var item in arr)
            if (ReadInt(item) is int id && id > 0) list.Add(id);
        return list.Count == 0 ? null : list;
    }

    private static string Trunc(string s, int n) => s.Length <= n ? s : s[..n] + "…";

    private static FilterCondition Cond(string key, object value) => new(key, new FilterMatch(value));

    private sealed record FilterMatch(object Value);
    private sealed record FilterCondition(string Key, FilterMatch Match);
}
