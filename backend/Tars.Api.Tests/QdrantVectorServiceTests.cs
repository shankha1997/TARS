using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Tars.Application.DTOs.Chat;
using Tars.Application.DTOs.Documents;
using Tars.Application.DTOs.Settings;
using Tars.Application.DTOs.Vector;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Application.Services;
using Tars.Domain.Catalog;
using Tars.Domain.Common;
using Tars.Domain.Entities;
using Tars.Domain.Enums;
using Tars.Domain.Exceptions;
using Tars.Infrastructure.DocumentProcessing.Brd;
using Tars.Infrastructure.External.Gemini;
using Tars.Infrastructure.External.Qdrant;
using Tars.Infrastructure.Persistence;
using Tars.Infrastructure.Security;
namespace Tars.Api.Tests;

public class QdrantVectorServiceTests
{
    private sealed record RecordedHttp(HttpMethod Method, Uri Uri, string? ApiKeyHeader, string Body);

    private sealed class StubHttpHandler(Func<HttpRequestMessage, string, HttpResponseMessage> fn) : HttpMessageHandler
    {
        public List<RecordedHttp> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            var apiKey = request.Headers.TryGetValues("api-key", out var vals) ? vals.FirstOrDefault() : null;
            Requests.Add(new RecordedHttp(request.Method, request.RequestUri!, apiKey, body));
            return fn(request, body);
        }
    }

    private sealed class SingleHttpFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static (QdrantVectorService Service, StubHttpHandler Http) CreateService(
        Func<HttpRequestMessage, string, HttpResponseMessage>? httpHandler = null,
        string apiKey = "secret-qdrant-key",
        string url = "https://cluster-abc.aws.cloud.qdrant.io",
        bool enabled = true)
    {
        var handler = new StubHttpHandler(httpHandler ?? ((_, _) => JsonResponse(HttpStatusCode.OK, """{"status":"ok"}""")));
        var client = new HttpClient(handler);
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Qdrant:Url"] = url,
                ["Qdrant:ApiKey"] = apiKey
            })
            .Build();
        var qOpts = new QdrantOptions
        {
            Enabled = enabled,
            Url = url,
            ApiKey = apiKey,
            CollectionName = "tars_brd_chunks",
            TimeoutSeconds = 10
        };
        var svc = new QdrantVectorService(
            new SingleHttpFactory(client),
            cfg,
            Options.Create(qOpts),
            Options.Create(new GeminiOptions()),
            NullLogger<QdrantVectorService>.Instance);
        return (svc, handler);
    }

    [Fact]
    public async Task VerifyConnectivityAsync_runs_read_only_get_collections_with_api_key_header()
    {
        var (svc, http) = CreateService((_, _) =>
            JsonResponse(HttpStatusCode.OK, """{"result":{"collections":[{"name":"tars_brd_chunks"},{"name":"other"}]},"status":"ok"}"""));

        var res = await svc.VerifyConnectivityAsync();

        Assert.True(res.Connected);
        Assert.Equal(2, res.CollectionCount);
        Assert.True(res.CollectionExists);
        var req = Assert.Single(http.Requests);
        Assert.Equal(HttpMethod.Get, req.Method);
        Assert.Equal("/collections", req.Uri.AbsolutePath);
        Assert.Equal("secret-qdrant-key", req.ApiKeyHeader);
    }

    [Fact]
    public async Task VerifyConnectivityAsync_distinguishes_missing_token_auth_permission_and_network_errors_with_redaction()
    {
        var (svcMissing, _) = CreateService(apiKey: "");
        var missingRes = await svcMissing.VerifyConnectivityAsync();
        Assert.False(missingRes.Connected);
        Assert.Equal("MissingToken", missingRes.ErrorCategory);

        const string secret = "super-secret-qdrant-jwt-token-123";
        var (svc401, _) = CreateService((_, _) =>
            JsonResponse(HttpStatusCode.Unauthorized, $$$"""{"status":{"error":"Unauthorized api-key {{{secret}}}"}}"""), apiKey: secret);
        var res401 = await svc401.VerifyConnectivityAsync();
        Assert.False(res401.Connected);
        Assert.Equal("InvalidCredentials", res401.ErrorCategory);
        Assert.DoesNotContain(secret, res401.Message ?? "", StringComparison.Ordinal);

        var (svc403, _) = CreateService((_, _) =>
            JsonResponse(HttpStatusCode.Forbidden, """{"status":{"error":"Forbidden permission denied"}}"""));
        var res403 = await svc403.VerifyConnectivityAsync();
        Assert.False(res403.Connected);
        Assert.Equal("InsufficientPermission", res403.ErrorCategory);

        var (svcNet, _) = CreateService((_, _) => throw new HttpRequestException($"TLS handshake failed with {secret}"), apiKey: secret);
        var resNet = await svcNet.VerifyConnectivityAsync();
        Assert.False(resNet.Connected);
        Assert.Equal("DnsTlsOrNetworkTimeout", resNet.ErrorCategory);
        Assert.DoesNotContain(secret, resNet.Message ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetReadOnlyStatusAsync_never_creates_collection_when_absent()
    {
        var (svc, http) = CreateService((_, _) =>
            JsonResponse(HttpStatusCode.OK, """{"result":{"collections":[]},"status":"ok"}"""));

        var status = await svc.GetReadOnlyStatusAsync();

        Assert.True(status.Connected);
        Assert.False(status.CollectionExists);
        Assert.Equal(0, status.RowCount);
        Assert.DoesNotContain(http.Requests, r => r.Method == HttpMethod.Put || r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task EnsureCollectionAsync_creates_named_vectors_and_payload_indexes_when_missing()
    {
        var (svc, http) = CreateService((req, _) =>
        {
            if (req.Method == HttpMethod.Get)
                return JsonResponse(HttpStatusCode.NotFound, """{"status":{"error":"Not found"}}""");
            return JsonResponse(HttpStatusCode.OK, """{"result":true,"status":"ok"}""");
        });

        await svc.EnsureCollectionAsync();

        Assert.Contains(http.Requests, r => r.Method == HttpMethod.Put && r.Uri.AbsolutePath == "/collections/tars_brd_chunks");
        var createReq = http.Requests.Single(r => r.Method == HttpMethod.Put && r.Uri.AbsolutePath == "/collections/tars_brd_chunks");
        var vectors = JsonNode.Parse(createReq.Body)!["vectors"]!;
        Assert.Equal(768, vectors["gemini"]!["size"]!.GetValue<int>());
        Assert.Equal("Cosine", vectors["gemini"]!["distance"]!.GetValue<string>());
        Assert.Equal(256, vectors["mock"]!["size"]!.GetValue<int>());

        var indexCalls = http.Requests.Where(r => r.Uri.AbsolutePath == "/collections/tars_brd_chunks/index").ToList();
        Assert.Equal(4, indexCalls.Count);
    }

    [Fact]
    public async Task UpsertPointsAsync_batches_by_100_and_omits_null_gemini_vector()
    {
        var (svc, http) = CreateService((_, _) => JsonResponse(HttpStatusCode.OK, """{"status":"ok"}"""));
        var points = new List<QdrantChunkPoint>
        {
            new(42, [0.5f, 0.5f], Enumerable.Repeat(0.1f, 768).ToArray(), 7, 15, "Leave", "SOP.pdf", "04 Steps", "04 Steps", 1, 2, 3, true, [11, 12]),
            new(43, [1.0f, 0.0f], null, 7, 15, "Leave", "BRD.pdf", "Intro", "Intro", 0, null, null, false)
        };
        for (var i = 0; i < 103; i++)
            points.Add(new QdrantChunkPoint((ulong)(1000 + i), [0.1f], null, 7, 15, "Leave", "Doc.pdf", "Sec", "Sec", i, 1, 1, false));

        await svc.UpsertPointsAsync(points);

        var batches = http.Requests.Where(r => r.Method == HttpMethod.Put && r.Uri.AbsolutePath == "/collections/tars_brd_chunks/points").ToList();
        Assert.Equal(2, batches.Count);
        var b0 = JsonNode.Parse(batches[0].Body)!["points"]!.AsArray();
        Assert.Equal(100, b0.Count);
        Assert.Equal(42UL, b0[0]!["id"]!.GetValue<ulong>());
        Assert.NotNull(b0[0]!["vector"]!["gemini"]);
        Assert.Equal(11, b0[0]!["payload"]!["image_ids"]!.AsArray()[0]!.GetValue<int>());
        Assert.Null(b0[1]!["vector"]!["gemini"]);
        Assert.False(b0[1]!["payload"]!["has_gemini"]!.GetValue<bool>());
    }

    [Fact]
    public async Task QueryAsync_and_Delete_send_expected_qdrant_rest_filters()
    {
        var (svc, http) = CreateService((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/points/query", StringComparison.Ordinal))
            {
                return JsonResponse(HttpStatusCode.OK, """
                {"result":{"points":[{"id":99,"score":0.88,"payload":{"project_id":2,"module_id":15,"module_name":"Leave","document_name":"SOP.pdf","section_title":"04 Steps","section_family":"04 Steps","chunk_index":3,"start_page":5,"end_page":6,"has_gemini":true,"image_ids":[501]}}]},"status":"ok"}
                """);
            }
            return JsonResponse(HttpStatusCode.OK, """{"status":"ok"}""");
        });

        var hits = await svc.QueryAsync([0.1f, 0.2f], "gemini", projectId: 2, moduleId: 15, limit: 25, hasGemini: true, documentName: "SOP.pdf");
        var hit = Assert.Single(hits);
        Assert.Equal(99, hit.ChunkId);
        Assert.Equal([501], hit.ImageIds);

        var qReq = Assert.Single(http.Requests, r => r.Uri.AbsolutePath.EndsWith("/points/query", StringComparison.Ordinal));
        var qJson = JsonNode.Parse(qReq.Body)!;
        Assert.Equal("gemini", qJson["using"]!.GetValue<string>());
        Assert.Equal(4, qJson["filter"]!["must"]!.AsArray().Count);

        await svc.DeleteByDocumentAsync(15, "SOP.pdf");
        await svc.DeleteByModuleAsync(15);
        await svc.DeleteByProjectAsync(2);
        await svc.DeleteByProjectDocumentAsync(2, "SOP.pdf");

        var delReqs = http.Requests.Where(r => r.Uri.AbsolutePath.EndsWith("/points/delete", StringComparison.Ordinal)).ToList();
        Assert.Equal(4, delReqs.Count);
    }

    [Fact]
    public async Task GetDocumentGeminiVectorsAsync_scrolls_and_parses_vectors()
    {
        var page = 0;
        var (svc, _) = CreateService((_, _) =>
        {
            page++;
            return page == 1
                ? JsonResponse(HttpStatusCode.OK, """{"result":{"points":[{"id":77,"vector":{"gemini":[0.4,0.6]}}],"next_page_offset":78},"status":"ok"}""")
                : JsonResponse(HttpStatusCode.OK, """{"result":{"points":[],"next_page_offset":null},"status":"ok"}""");
        });

        var map = await svc.GetDocumentGeminiVectorsAsync(15, "SOP.pdf");

        var kv = Assert.Single(map);
        Assert.Equal(77, kv.Key);
        Assert.Equal([0.4f, 0.6f], kv.Value);
    }

    [Fact]
    public void QdrantSettingsService_resolves_candidate_and_validates_https_endpoints()
    {
        Assert.True(QdrantSettingsService.IsValidHttpsOrLoopbackEndpoint("https://e82dd7b8-84e5-464d-ae27-effbfe886c02.ap-northeast-2-0.aws.cloud.qdrant.io"));
        Assert.True(QdrantSettingsService.IsValidHttpsOrLoopbackEndpoint("http://localhost:6333"));
        Assert.False(QdrantSettingsService.IsValidHttpsOrLoopbackEndpoint("http://remote-qdrant.example.com:6333"));
        Assert.False(QdrantSettingsService.IsValidHttpsOrLoopbackEndpoint("not-a-uri"));

        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=localhost;Database=TarsChatbotStudioDb;Trusted_Connection=True;",
                ["Qdrant:ApiKey"] = "secret-from-user-secrets-1234"
            })
            .Build();
        var repo = new AiSettingsRepository(new DbConnectionFactory(cfg));
        var dp = DataProtectionProvider.Create("SupportAgent");
        var settingsSvc = new QdrantSettingsService(
            repo,
            dp,
            cfg,
            Options.Create(new QdrantOptions()),
            NullLogger<QdrantSettingsService>.Instance);

        var baseResolved = settingsSvc.Resolve();
        Assert.Equal("UserSecrets", baseResolved.TokenSource);
        Assert.Equal("1234", baseResolved.TokenLast4);
        Assert.Equal("tars_brd_chunks", baseResolved.Settings.CollectionName);

        var candResolved = settingsSvc.Resolve(new VectorTokenValidateDto
        {
            Token = "ui-token-7766",
            CollectionName = "custom_col"
        });
        Assert.Equal("Candidate", candResolved.TokenSource);
        Assert.Equal("7766", candResolved.TokenLast4);
        Assert.Equal("custom_col", candResolved.Settings.CollectionName);
    }
}
