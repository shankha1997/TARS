using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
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

public sealed record QdrantConnectionSettings(
    bool Enabled,
    string Endpoint,
    string Token,
    string CollectionName,
    int TimeoutSeconds)
{
    public bool HasToken => !string.IsNullOrWhiteSpace(Token);
    public bool IsConfigured => Enabled && !string.IsNullOrWhiteSpace(Endpoint) && (HasToken || IsLocalEndpoint(Endpoint));

    private static bool IsLocalEndpoint(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsLoopback;
}

/// Manages Qdrant Cloud vector collections, hybrid named-vector indexing (`gemini` 768-d + `mock` 256-d), and filtered similarity queries.
public sealed class QdrantVectorService(
    IHttpClientFactory http,
    IConfiguration configuration,
    IOptions<QdrantOptions> options,
    IOptions<GeminiOptions> geminiOptions,
    ILogger<QdrantVectorService> log,
    QdrantSettingsService? settingsService = null)
{
    public const string HttpClientName = "qdrant";
    public const string GeminiVectorName = "gemini";
    public const string MockVectorName = "mock";
    private const int UpsertBatchSize = 100;

    private readonly QdrantOptions _o = options.Value;
    private readonly GeminiOptions _gemini = geminiOptions.Value;
    private readonly SemaphoreSlim _ensureLock = new(1, 1);
    private volatile bool _collectionEnsured;

    public Task EnsureLoadedAsync(CancellationToken ct = default) =>
        settingsService is null ? Task.CompletedTask : settingsService.EnsureLoadedAsync(ct);

    public async Task<bool> IsConfiguredAsync(CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        return CurrentSettings().IsConfigured;
    }

    public void ResetCollectionEnsured() => _collectionEnsured = false;

    public QdrantConnectionSettings CurrentSettings()
    {
        if (settingsService is not null)
            return settingsService.Resolve().Settings;
        var (enabled, ep, key, col, timeout) = _o.Resolve(configuration);
        return new QdrantConnectionSettings(enabled, ep, key, col, timeout);
    }

    public bool IsEnabled => CurrentSettings().Enabled;
    public bool HasToken => CurrentSettings().HasToken;
    public bool IsConfigured => CurrentSettings().IsConfigured;

    public static string SectionFamilyOf(string? sectionTitle) =>
        string.IsNullOrWhiteSpace(sectionTitle) ? "" : sectionTitle.Split(" › ")[0];

    /// Strictly read-only Qdrant Cloud REST probe (`GET /collections`).
    public async Task<VectorVerifyResultDto> VerifyConnectivityAsync(CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        var cfg = CurrentSettings();
        var result = await VerifyConnectivityInternalAsync(cfg, ct);
        if (settingsService is not null && cfg.HasToken)
            await settingsService.RecordValidationAsync(cfg.Token, result.Connected, ct);
        return result;
    }

    /// Strictly read-only probe against candidate settings before saving them.
    public Task<VectorVerifyResultDto> VerifyConnectivityAsync(QdrantConnectionSettings candidateCfg, CancellationToken ct = default) =>
        VerifyConnectivityInternalAsync(candidateCfg, ct);

    private async Task<VectorVerifyResultDto> VerifyConnectivityInternalAsync(QdrantConnectionSettings cfg, CancellationToken ct)
    {
        if (!cfg.Enabled)
        {
            return new VectorVerifyResultDto(false, 0, [], false, cfg.Endpoint, cfg.CollectionName,
                ErrorCategory: "Disabled", BlockedStep: "Configuration",
                Message: "Qdrant vector database is disabled (SQL lexical RAG fallback active).");
        }

        if (string.IsNullOrWhiteSpace(cfg.Endpoint) || !QdrantSettingsService.IsValidHttpsOrLoopbackEndpoint(cfg.Endpoint))
        {
            return new VectorVerifyResultDto(false, 0, [], false, cfg.Endpoint, cfg.CollectionName,
                ErrorCategory: "InvalidEndpoint", BlockedStep: "Endpoint validation",
                Message: "Qdrant URL must be a valid HTTPS URL (e.g. https://<cluster>.cloud.qdrant.io) or localhost loopback.");
        }

        if (!cfg.IsConfigured)
        {
            return new VectorVerifyResultDto(false, 0, [], false, cfg.Endpoint, cfg.CollectionName,
                ErrorCategory: "MissingToken", BlockedStep: "Qdrant API key authentication",
                Message: "No Qdrant Cloud API key is configured. Paste your API key in AI Settings & Usage (or set QDRANT_API_KEY / user-secrets 'Qdrant:ApiKey').");
        }

        try
        {
            var (status, rawBody) = await SendRawAsync(cfg, HttpMethod.Get, "collections", payload: null, cfg.TimeoutSeconds, ct);
            return ParseListCollectionsResponse(status, rawBody, cfg);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            var (cat, step, safeMsg) = ClassifyException(ex, cfg);
            log.LogWarning("Qdrant read-only check failed ({Category} at {Step}): {Msg}", cat, step, safeMsg);
            return new VectorVerifyResultDto(false, 0, [], false, cfg.Endpoint, cfg.CollectionName,
                ErrorCategory: cat, BlockedStep: step, Message: safeMsg);
        }
    }

    public VectorVerifyResultDto ParseListCollectionsResponse(HttpStatusCode statusCode, string rawBody, QdrantConnectionSettings cfg)
    {
        var safeBody = Redact(rawBody, cfg.Token);
        JsonNode? doc = null;
        if (!string.IsNullOrWhiteSpace(safeBody))
        {
            try { doc = JsonNode.Parse(safeBody); }
            catch
            {
                return new VectorVerifyResultDto(false, 0, [], false, cfg.Endpoint, cfg.CollectionName,
                    ErrorCategory: statusCode == HttpStatusCode.Unauthorized ? "InvalidCredentials"
                        : statusCode == HttpStatusCode.Forbidden ? "InsufficientPermission"
                        : "UnexpectedApiResponse",
                    BlockedStep: "GET /collections",
                    Message: $"HTTP {(int)statusCode} returned non-JSON payload: {Trunc(safeBody, 200)}");
            }
        }

        var statusStr = ReadStr(doc?["status"]);
        var colArr = doc?["result"]?["collections"] as JsonArray;
        if ((int)statusCode is >= 200 and < 300
            && string.Equals(statusStr, "ok", StringComparison.OrdinalIgnoreCase)
            && colArr is not null)
        {
            var names = colArr
                .Select(n => ReadStr(n?["name"]))
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n!)
                .ToList();
            var exists = names.Contains(cfg.CollectionName, StringComparer.OrdinalIgnoreCase);
            var okMsg = exists
                ? $"Connected to Qdrant Cloud ({names.Count} collection(s); '{cfg.CollectionName}' active)."
                : $"Connected to Qdrant Cloud ({names.Count} collection(s)). Collection '{cfg.CollectionName}' will be created automatically on first upload or Sync All.";
            return new VectorVerifyResultDto(
                Connected: true,
                CollectionCount: names.Count,
                Collections: names,
                CollectionExists: exists,
                Endpoint: cfg.Endpoint,
                CollectionName: cfg.CollectionName,
                ErrorCategory: null,
                BlockedStep: null,
                Message: okMsg);
        }

        var (cat, step, msg) = ClassifyApiFailure(statusCode, doc, safeBody);
        return new VectorVerifyResultDto(false, 0, [], false, cfg.Endpoint, cfg.CollectionName,
            ErrorCategory: cat, BlockedStep: step, Message: msg);
    }

    /// Reads collection point count strictly read-only if the target collection already exists.
    public async Task<(bool Connected, bool CollectionExists, long RowCount, string? ErrorCategory, string? Message)> GetReadOnlyStatusAsync(CancellationToken ct = default)
    {
        var probe = await VerifyConnectivityAsync(ct);
        if (!probe.Connected)
            return (false, false, 0, probe.ErrorCategory, probe.Message);
        if (!probe.CollectionExists)
            return (true, false, 0, null, $"Connected ({probe.CollectionCount} collections); '{probe.CollectionName}' not yet created.");

        try
        {
            var count = await CountAsync(ct);
            return (true, true, count, null, $"Connected · {count} points in '{probe.CollectionName}'.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            var cfg = CurrentSettings();
            var (cat, _, safe) = ClassifyException(ex, cfg);
            return (true, true, 0, cat, safe);
        }
    }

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
        await EnsureLoadedAsync(ct);
        var cfg = RequireConfigured();
        var col = Uri.EscapeDataString(cfg.CollectionName);

        var (getStatus, getBody) = await SendRawAsync(cfg, HttpMethod.Get, $"collections/{col}", payload: null, cfg.TimeoutSeconds, ct);
        if (getStatus == HttpStatusCode.NotFound)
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
            await EnsureSuccessAsync(cfg, HttpMethod.Put, $"collections/{col}", createBody, cfg.TimeoutSeconds, ct);
            log.LogInformation("Created Qdrant collection '{Collection}' ({Gemini}d gemini + {Mock}d mock).",
                cfg.CollectionName, geminiSize, GeminiClientService.MockDimensions);
        }
        else if ((int)getStatus is < 200 or >= 300)
        {
            ThrowApiError(getStatus, getBody, cfg);
        }

        // Qdrant Cloud strict mode requires payload indexes for filtered search, scroll, and deletion.
        foreach (var (field, schema) in new (string Field, string Schema)[]
        {
            ("project_id", "integer"),
            ("module_id", "integer"),
            ("document_name", "keyword"),
            ("has_gemini", "bool")
        })
        {
            await EnsureSuccessAsync(cfg, HttpMethod.Put, $"collections/{col}/index?wait=true",
                new { field_name = field, field_schema = schema }, cfg.TimeoutSeconds, ct);
        }
        _collectionEnsured = true;
    }

    public async Task UpsertPointsAsync(IReadOnlyList<QdrantChunkPoint> points, CancellationToken ct = default)
    {
        if (points.Count == 0) return;
        await EnsureLoadedAsync(ct);
        var cfg = RequireConfigured();
        var col = Uri.EscapeDataString(cfg.CollectionName);
        var geminiSize = _gemini.EmbeddingDimensions > 0 ? _gemini.EmbeddingDimensions : 768;
        var upsertTimeout = Math.Max(30, cfg.TimeoutSeconds * 3);

        foreach (var batch in points.Chunk(UpsertBatchSize))
        {
            var pointObjs = new List<object>(batch.Length);
            foreach (var p in batch)
            {
                var hasGemini = p.GeminiVector is { Length: > 0 } && p.GeminiVector.Length == geminiSize;
                var vectors = new Dictionary<string, float[]>(2)
                {
                    [MockVectorName] = p.MockVector
                };
                if (hasGemini)
                    vectors[GeminiVectorName] = p.GeminiVector!;

                var payload = new Dictionary<string, object?>
                {
                    ["project_id"] = p.ProjectId,
                    ["module_id"] = p.ModuleId,
                    ["module_name"] = Clip(p.ModuleName, 256),
                    ["document_name"] = Clip(p.DocumentName, 512),
                    ["section_title"] = Clip(p.SectionTitle, 512),
                    ["section_family"] = Clip(p.SectionFamily, 512),
                    ["chunk_index"] = p.ChunkIndex,
                    ["start_page"] = p.StartPage,
                    ["end_page"] = p.EndPage,
                    ["has_gemini"] = p.HasGemini && hasGemini,
                    ["image_ids"] = p.ImageIds is { Count: > 0 } ? p.ImageIds : null
                };

                pointObjs.Add(new { id = p.Id, vector = vectors, payload });
            }

            await EnsureSuccessAsync(cfg, HttpMethod.Put, $"collections/{col}/points?wait=true",
                new { points = pointObjs }, upsertTimeout, ct);
        }
    }

    public Task<List<QdrantScoredPoint>> QueryAsync(
        float[] vector, string vectorName, int? projectId, int? moduleId, int limit, CancellationToken ct = default) =>
        QueryAsync(vector, vectorName, projectId, moduleId, limit, hasGemini: null, ct: ct);

    public Task<List<QdrantScoredPoint>> QueryAsync(
        float[] vector, string vectorName, int? projectId, int? moduleId, int limit, bool? hasGemini, CancellationToken ct = default) =>
        QueryAsync(vector, vectorName, projectId, moduleId, limit, hasGemini, documentName: null, ct: ct);

    public async Task<List<QdrantScoredPoint>> QueryAsync(
        float[] vector, string vectorName, int? projectId, int? moduleId, int limit, bool? hasGemini, string? documentName, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        var cfg = RequireConfigured();
        var col = Uri.EscapeDataString(cfg.CollectionName);
        var filter = BuildFilter(projectId, moduleId, documentName, hasGemini);

        var body = new Dictionary<string, object?>
        {
            ["query"] = vector,
            ["using"] = vectorName,
            ["limit"] = Math.Max(1, limit),
            ["with_payload"] = true
        };
        if (filter is not null) body["filter"] = filter;

        var doc = await EnsureSuccessJsonAsync(cfg, HttpMethod.Post, $"collections/{col}/points/query", body, cfg.TimeoutSeconds, ct);
        var pts = doc?["result"]?["points"] as JsonArray ?? new JsonArray();
        var hits = new List<QdrantScoredPoint>(pts.Count);

        foreach (var item in pts)
        {
            var idVal = ReadUlongId(item?["id"]);
            if (idVal is null or <= 0 or > int.MaxValue) continue;
            var score = item?["score"]?.GetValue<double>() ?? 0d;
            var p = item?["payload"];

            hits.Add(new QdrantScoredPoint(
                ChunkId: (int)idVal.Value,
                Score: score,
                ProjectId: ReadInt(p?["project_id"]) ?? 0,
                ModuleId: ReadInt(p?["module_id"]) ?? 0,
                ModuleName: ReadStr(p?["module_name"]) ?? "",
                DocumentName: ReadStr(p?["document_name"]) ?? "",
                SectionTitle: EmptyToNull(ReadStr(p?["section_title"])),
                SectionFamily: ReadStr(p?["section_family"]) ?? "",
                ChunkIndex: ReadInt(p?["chunk_index"]) ?? 0,
                StartPage: ReadPositiveInt(p?["start_page"]),
                EndPage: ReadPositiveInt(p?["end_page"]),
                HasGemini: ReadBool(p?["has_gemini"]),
                ImageIds: ReadIntArray(p?["image_ids"])));
        }
        return hits;
    }

    public Task DeleteByDocumentAsync(int moduleId, string documentName, CancellationToken ct = default) =>
        DeleteByFilterAsync(BuildFilter(projectId: null, moduleId: moduleId, documentName: documentName, hasGemini: null)!, ct);

    public Task DeleteByProjectDocumentAsync(int projectId, string documentName, CancellationToken ct = default) =>
        DeleteByFilterAsync(BuildFilter(projectId: projectId, moduleId: null, documentName: documentName, hasGemini: null)!, ct);

    public Task DeleteByModuleAsync(int moduleId, CancellationToken ct = default) =>
        DeleteByFilterAsync(BuildFilter(projectId: null, moduleId: moduleId, documentName: null, hasGemini: null)!, ct);

    public Task DeleteByProjectAsync(int projectId, CancellationToken ct = default) =>
        DeleteByFilterAsync(BuildFilter(projectId: projectId, moduleId: null, documentName: null, hasGemini: null)!, ct);

    public async Task UpdateModuleNameAsync(int moduleId, string newModuleName, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        var cfg = RequireConfigured();
        var col = Uri.EscapeDataString(cfg.CollectionName);
        var filter = BuildFilter(projectId: null, moduleId: moduleId, documentName: null, hasGemini: null);
        await EnsureSuccessAsync(cfg, HttpMethod.Post, $"collections/{col}/points/payload?wait=true",
            new { payload = new { module_name = Clip(newModuleName, 256) }, filter }, cfg.TimeoutSeconds, ct);
    }

    public async Task<long> CountAsync(CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        var cfg = RequireConfigured();
        var col = Uri.EscapeDataString(cfg.CollectionName);
        var (status, body) = await SendRawAsync(cfg, HttpMethod.Get, $"collections/{col}", payload: null, cfg.TimeoutSeconds, ct);
        if (status == HttpStatusCode.NotFound) return 0;
        if ((int)status is < 200 or >= 300) ThrowApiError(status, body, cfg);

        var doc = ParseJsonSafe(body);
        var pts = ReadLong(doc?["result"]?["points_count"]);
        if (pts is not null) return pts.Value;
        return ReadLong(doc?["result"]?["vectors_count"]) ?? 0;
    }

    /// Reads stored Gemini vectors for one document's chunks from Qdrant (avoids re-embedding unchanged chunks on re-upload).
    public async Task<Dictionary<int, float[]>> GetDocumentGeminiVectorsAsync(int moduleId, string documentName, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        var cfg = RequireConfigured();
        var col = Uri.EscapeDataString(cfg.CollectionName);
        var filter = BuildFilter(projectId: null, moduleId: moduleId, documentName: documentName, hasGemini: true);
        var vectors = new Dictionary<int, float[]>();
        JsonNode? offset = null;

        while (true)
        {
            var body = new Dictionary<string, object?>
            {
                ["filter"] = filter,
                ["limit"] = UpsertBatchSize,
                ["with_vector"] = new[] { GeminiVectorName },
                ["with_payload"] = false
            };
            if (offset is not null) body["offset"] = offset.DeepClone();

            var doc = await EnsureSuccessJsonAsync(cfg, HttpMethod.Post, $"collections/{col}/points/scroll", body, cfg.TimeoutSeconds, ct);
            var pts = doc?["result"]?["points"] as JsonArray ?? new JsonArray();
            if (pts.Count == 0) break;

            foreach (var item in pts)
            {
                var idVal = ReadUlongId(item?["id"]);
                if (idVal is null or <= 0 or > int.MaxValue) continue;
                var vecArr = item?["vector"]?[GeminiVectorName] as JsonArray;
                if (vecArr is not { Count: > 0 }) continue;

                var floats = new float[vecArr.Count];
                for (var i = 0; i < vecArr.Count; i++)
                    floats[i] = vecArr[i]?.GetValue<float>() ?? 0f;
                vectors[(int)idVal.Value] = floats;
            }

            offset = doc?["result"]?["next_page_offset"];
            if (offset is null) break;
        }
        return vectors;
    }

    public (int HttpStatus, string ErrorCategory, string BlockedStep, string Message) DescribeFailure(Exception ex)
    {
        var cfg = CurrentSettings();
        if (ex is QdrantApiException qex)
            return (qex.HttpStatus, qex.ErrorCategory, qex.BlockedStep, Redact(qex.Message, cfg.Token));

        var (cat, step, safe) = ClassifyException(ex, cfg);
        return cat switch
        {
            "InvalidCredentials" => (StatusCodes.Status401Unauthorized, cat, step, safe),
            "InsufficientPermission" => (StatusCodes.Status403Forbidden, cat, step, safe),
            "DnsTlsOrNetworkTimeout" => (StatusCodes.Status503ServiceUnavailable, cat, step, safe),
            _ => (StatusCodes.Status502BadGateway, cat, step, $"Qdrant operation failed: {safe}")
        };
    }

    private async Task DeleteByFilterAsync(object filter, CancellationToken ct)
    {
        await EnsureLoadedAsync(ct);
        var cfg = RequireConfigured();
        var col = Uri.EscapeDataString(cfg.CollectionName);
        await EnsureSuccessAsync(cfg, HttpMethod.Post, $"collections/{col}/points/delete?wait=true",
            new { filter }, cfg.TimeoutSeconds, ct);
    }

    private async Task EnsureSuccessAsync(QdrantConnectionSettings cfg, HttpMethod method, string relativePath, object? payload, int timeoutSec, CancellationToken ct)
    {
        var (status, body) = await SendRawAsync(cfg, method, relativePath, payload, timeoutSec, ct);
        if ((int)status is < 200 or >= 300)
            ThrowApiError(status, body, cfg, relativePath);
    }

    private async Task<JsonNode?> EnsureSuccessJsonAsync(QdrantConnectionSettings cfg, HttpMethod method, string relativePath, object? payload, int timeoutSec, CancellationToken ct)
    {
        var (status, body) = await SendRawAsync(cfg, method, relativePath, payload, timeoutSec, ct);
        if ((int)status is < 200 or >= 300)
            ThrowApiError(status, body, cfg, relativePath);
        return ParseJsonSafe(body);
    }

    private async Task<(HttpStatusCode Status, string Body)> SendRawAsync(
        QdrantConnectionSettings cfg, HttpMethod method, string relativePath, object? payload, int timeoutSec, CancellationToken ct)
    {
        var baseUri = new Uri(cfg.Endpoint.TrimEnd('/') + "/");
        var uri = new Uri(baseUri, relativePath.TrimStart('/'));

        var client = http.CreateClient(HttpClientName);
        using var req = new HttpRequestMessage(method, uri);
        if (cfg.HasToken)
            req.Headers.TryAddWithoutValidation("api-key", cfg.Token);
        if (payload is not null)
        {
            var json = JsonSerializer.Serialize(payload, JsonDefaults.Web);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(2, timeoutSec)));
        using var res = await client.SendAsync(req, timeoutCts.Token);
        var body = await res.Content.ReadAsStringAsync(timeoutCts.Token);
        return (res.StatusCode, body);
    }

    private static object? BuildFilter(int? projectId, int? moduleId, string? documentName, bool? hasGemini)
    {
        var must = new List<object>(4);
        if (projectId is int pid) must.Add(new { key = "project_id", match = new { value = pid } });
        if (moduleId is int mid) must.Add(new { key = "module_id", match = new { value = mid } });
        if (hasGemini is bool hg) must.Add(new { key = "has_gemini", match = new { value = hg } });
        if (!string.IsNullOrWhiteSpace(documentName)) must.Add(new { key = "document_name", match = new { value = documentName.Trim() } });
        return must.Count > 0 ? new { must } : null;
    }

    private QdrantConnectionSettings RequireConfigured()
    {
        var cfg = CurrentSettings();
        if (!cfg.Enabled)
            throw new InvalidOperationException("Qdrant vector store is disabled.");
        if (!cfg.IsConfigured)
            throw new InvalidOperationException("Qdrant Cloud API key is not configured. Add it in AI Settings & Usage or set QDRANT_API_KEY.");
        return cfg;
    }

    private static (string Category, string BlockedStep, string Message) ClassifyException(Exception ex, QdrantConnectionSettings cfg)
    {
        var raw = $"{ex.GetType().Name}: {ex.Message} {ex.InnerException?.Message}";
        var safe = Redact(raw, cfg.Token);

        if (ex is TaskCanceledException or TimeoutException or HttpRequestException or SocketException or AuthenticationException
            || ex.InnerException is SocketException or AuthenticationException)
        {
            return ("DnsTlsOrNetworkTimeout", "HTTPS / TLS handshake or outbound network",
                $"Network, DNS, TLS, or timeout error reaching Qdrant endpoint ({Trunc(safe, 220)}).");
        }

        return ("UnexpectedApiError", "Qdrant REST call", Trunc(safe, 220));
    }

    private static (string Category, string BlockedStep, string Message) ClassifyApiFailure(
        HttpStatusCode status, JsonNode? doc, string safeBody, string? endpointLabel = null)
    {
        var errStr = ReadQdrantError(doc);
        var detail = string.IsNullOrWhiteSpace(errStr) ? Trunc(safeBody, 200) : Trunc(errStr, 200);
        var step = endpointLabel ?? "GET /collections";

        if (status == HttpStatusCode.Unauthorized
            || detail.Contains("unauthorized", StringComparison.OrdinalIgnoreCase)
            || detail.Contains("invalid api key", StringComparison.OrdinalIgnoreCase)
            || detail.Contains("must specify api-key", StringComparison.OrdinalIgnoreCase))
        {
            return ("InvalidCredentials", "API key authentication",
                $"Qdrant rejected the API key (HTTP {(int)status}): {detail}");
        }

        if (status == HttpStatusCode.Forbidden
            || detail.Contains("forbidden", StringComparison.OrdinalIgnoreCase)
            || detail.Contains("permission", StringComparison.OrdinalIgnoreCase)
            || detail.Contains("read-only", StringComparison.OrdinalIgnoreCase))
        {
            return ("InsufficientPermission", step,
                $"Qdrant API key lacks permission for {step} (HTTP {(int)status}): {detail}");
        }

        return ("UnexpectedApiResponse", step,
            $"Qdrant returned HTTP {(int)status}: {detail}");
    }

    private static void ThrowApiError(HttpStatusCode status, string rawBody, QdrantConnectionSettings cfg, string? step = null)
    {
        var safe = Redact(rawBody, cfg.Token);
        var doc = ParseJsonSafe(safe);
        var (cat, s, msg) = ClassifyApiFailure(status, doc, safe, step);
        var httpCode = cat switch
        {
            "InvalidCredentials" => StatusCodes.Status401Unauthorized,
            "InsufficientPermission" => StatusCodes.Status403Forbidden,
            _ => (int)status is >= 400 and < 500 ? (int)status : StatusCodes.Status502BadGateway
        };
        throw new QdrantApiException(httpCode, cat, s, msg);
    }

    private sealed class QdrantApiException(int httpStatus, string errorCategory, string blockedStep, string message)
        : Exception(message)
    {
        public int HttpStatus { get; } = httpStatus;
        public string ErrorCategory { get; } = errorCategory;
        public string BlockedStep { get; } = blockedStep;
    }

    private static string? ReadQdrantError(JsonNode? doc)
    {
        if (doc?["status"] is JsonObject statusObj)
            return ReadStr(statusObj["error"]) ?? statusObj.ToJsonString();
        var s = ReadStr(doc?["status"]);
        return s is not null && !string.Equals(s, "ok", StringComparison.OrdinalIgnoreCase) ? s : null;
    }

    private static JsonNode? ParseJsonSafe(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonNode.Parse(json); }
        catch { return null; }
    }

    private static ulong? ReadUlongId(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<ulong>(out var u)) return u;
        if (v.TryGetValue<long>(out var l) && l >= 0) return (ulong)l;
        return ulong.TryParse(v.ToString(), out var p) ? p : null;
    }

    private static int? ReadInt(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l) && l is >= int.MinValue and <= int.MaxValue) return (int)l;
        return null;
    }

    private static int? ReadPositiveInt(JsonNode? node) => ReadInt(node) is > 0 and var n ? n : null;

    private static long? ReadLong(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<int>(out var i)) return i;
        return long.TryParse(v.ToString(), out var parsed) ? parsed : null;
    }

    private static string? ReadStr(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static string? EmptyToNull(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static bool ReadBool(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    private static List<int>? ReadIntArray(JsonNode? node)
    {
        if (node is not JsonArray arr || arr.Count == 0) return null;
        var list = new List<int>(arr.Count);
        foreach (var x in arr)
            if (ReadInt(x) is > 0 and var id) list.Add(id);
        return list.Count > 0 ? list : null;
    }

    private static string Redact(string text, string secret) =>
        string.IsNullOrWhiteSpace(secret) || string.IsNullOrEmpty(text)
            ? text
            : text.Replace(secret, "[REDACTED]", StringComparison.Ordinal);

    private static string Clip(string? s, int maxLen) =>
        string.IsNullOrEmpty(s) ? "" : s.Length <= maxLen ? s : s[..maxLen];

    private static string Trunc(string s, int n) => s.Length <= n ? s : s[..n] + "…";
}
