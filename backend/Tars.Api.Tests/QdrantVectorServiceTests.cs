using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tars.Api.Models;
using Tars.Api.Services;

namespace Tars.Api.Tests;

public class QdrantVectorServiceTests
{
    private sealed record RecordedRequest(HttpMethod Method, Uri Uri, string? ApiKeyHeader, string Body);

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, string, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<RecordedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            var apiKey = request.Headers.TryGetValues("api-key", out var values) ? values.FirstOrDefault() : null;
            Requests.Add(new RecordedRequest(request.Method, request.RequestUri!, apiKey, body));
            return responder(request, body);
        }
    }

    private sealed class SingleClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private static (QdrantVectorService Service, StubHttpMessageHandler Handler) CreateService(
        Func<HttpRequestMessage, string, HttpResponseMessage> responder,
        Action<QdrantOptions>? configureQdrant = null,
        Action<GeminiOptions>? configureGemini = null)
    {
        var qOpts = new QdrantOptions { Enabled = true, BaseUrl = "http://localhost:6333", CollectionName = "tars_brd_chunks" };
        configureQdrant?.Invoke(qOpts);
        var gOpts = new GeminiOptions { EmbeddingDimensions = 768 };
        configureGemini?.Invoke(gOpts);

        var handler = new StubHttpMessageHandler(responder);
        var client = new HttpClient(handler) { BaseAddress = new Uri(qOpts.BaseUrl.TrimEnd('/') + "/") };
        if (!string.IsNullOrWhiteSpace(qOpts.ApiKey))
            client.DefaultRequestHeaders.Add("api-key", qOpts.ApiKey);

        var svc = new QdrantVectorService(
            new SingleClientFactory(client),
            Options.Create(qOpts),
            Options.Create(gOpts),
            NullLogger<QdrantVectorService>.Instance);
        return (svc, handler);
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task EnsureCollectionAsync_creates_named_vectors_and_payload_indexes_when_missing()
    {
        var (svc, handler) = CreateService((req, _) =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/collections/tars_brd_chunks")
                return JsonResponse(HttpStatusCode.NotFound, """{"status":{"error":"Not found"}}""");
            return JsonResponse(HttpStatusCode.OK, """{"result":true,"status":"ok"}""");
        }, q => q.ApiKey = "test-secret-key");

        await svc.EnsureCollectionAsync();

        Assert.Equal(6, handler.Requests.Count);
        Assert.All(handler.Requests, r => Assert.Equal("test-secret-key", r.ApiKeyHeader));

        var getReq = handler.Requests[0];
        Assert.Equal(HttpMethod.Get, getReq.Method);
        Assert.Equal("/collections/tars_brd_chunks", getReq.Uri.AbsolutePath);

        var createReq = handler.Requests[1];
        Assert.Equal(HttpMethod.Put, createReq.Method);
        Assert.Equal("/collections/tars_brd_chunks", createReq.Uri.AbsolutePath);
        var createJson = JsonNode.Parse(createReq.Body)!;
        Assert.Equal(768, createJson["vectors"]?["gemini"]?["size"]?.GetValue<int>());
        Assert.Equal("Cosine", createJson["vectors"]?["gemini"]?["distance"]?.GetValue<string>());
        Assert.Equal(256, createJson["vectors"]?["mock"]?["size"]?.GetValue<int>());
        Assert.Equal("Cosine", createJson["vectors"]?["mock"]?["distance"]?.GetValue<string>());

        var expectedIndexes = new Dictionary<string, string>
        {
            ["projectId"] = "integer",
            ["moduleId"] = "integer",
            ["documentName"] = "keyword",
            ["sectionFamily"] = "keyword"
        };
        var actualIndexes = new Dictionary<string, string>();
        foreach (var idxReq in handler.Requests.Skip(2))
        {
            Assert.Equal(HttpMethod.Put, idxReq.Method);
            Assert.Equal("/collections/tars_brd_chunks/index", idxReq.Uri.AbsolutePath);
            Assert.Equal("?wait=true", idxReq.Uri.Query);
            var idxJson = JsonNode.Parse(idxReq.Body)!;
            actualIndexes[idxJson["field_name"]!.GetValue<string>()] = idxJson["field_schema"]!.GetValue<string>();
        }
        Assert.Equal(expectedIndexes, actualIndexes);
    }

    [Fact]
    public async Task EnsureCollectionAsync_skips_create_when_collection_exists()
    {
        var (svc, handler) = CreateService((_, _) =>
            JsonResponse(HttpStatusCode.OK, """{"result":{"status":"green"},"status":"ok"}"""));

        await svc.EnsureCollectionAsync();

        Assert.Equal(5, handler.Requests.Count);
        Assert.Equal(HttpMethod.Get, handler.Requests[0].Method);
        Assert.DoesNotContain(handler.Requests.Skip(1), r => r.Uri.AbsolutePath == "/collections/tars_brd_chunks");
    }

    [Fact]
    public async Task UpsertPointsAsync_serializes_named_vectors_metadata_and_batches_by_100()
    {
        var (svc, handler) = CreateService((_, _) =>
            JsonResponse(HttpStatusCode.OK, """{"result":{"operation_id":1,"status":"completed"},"status":"ok"}"""));

        var points = new List<QdrantChunkPoint>
        {
            new(
                Id: 42,
                MockVector: [0.5f, 0.5f],
                GeminiVector: [0.1f, 0.2f, 0.3f],
                ProjectId: 7,
                ModuleId: 15,
                ModuleName: "Cluster Master",
                DocumentName: "Cluster Master - SOP.pdf",
                SectionTitle: "04 Procedure 2 — Create a cluster › B. Details",
                SectionFamily: "04 Procedure 2 — Create a cluster",
                ChunkIndex: 3,
                StartPage: 5,
                EndPage: 6,
                HasGemini: true,
                ImageIds: [101, 102]),
            new(
                Id: 43,
                MockVector: [1.0f, 0.0f],
                GeminiVector: null,
                ProjectId: 7,
                ModuleId: 15,
                ModuleName: "Cluster Master",
                DocumentName: "Cluster Master - BRD.pdf",
                SectionTitle: "Overview",
                SectionFamily: "Overview",
                ChunkIndex: 0,
                StartPage: null,
                EndPage: null,
                HasGemini: false)
        };
        for (var i = 0; i < 103; i++)
        {
            points.Add(new QdrantChunkPoint((ulong)(1000 + i), [0.1f], null, 7, 15, "Cluster Master", "Doc.pdf", "Sec", "Sec", i, 1, 1, false));
        }

        await svc.UpsertPointsAsync(points);

        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, r =>
        {
            Assert.Equal(HttpMethod.Put, r.Method);
            Assert.Equal("/collections/tars_brd_chunks/points", r.Uri.AbsolutePath);
            Assert.Equal("?wait=true", r.Uri.Query);
        });

        var batch1 = JsonNode.Parse(handler.Requests[0].Body)!["points"]!.AsArray();
        var batch2 = JsonNode.Parse(handler.Requests[1].Body)!["points"]!.AsArray();
        Assert.Equal(100, batch1.Count);
        Assert.Equal(5, batch2.Count);

        var p1 = batch1[0]!;
        Assert.Equal(42UL, p1["id"]!.GetValue<ulong>());
        Assert.Equal(2, p1["vector"]!["mock"]!.AsArray().Count);
        Assert.Equal(3, p1["vector"]!["gemini"]!.AsArray().Count);
        Assert.Equal(7, p1["payload"]!["projectId"]!.GetValue<int>());
        Assert.Equal(15, p1["payload"]!["moduleId"]!.GetValue<int>());
        Assert.Equal("Cluster Master", p1["payload"]!["moduleName"]!.GetValue<string>());
        Assert.Equal("Cluster Master - SOP.pdf", p1["payload"]!["documentName"]!.GetValue<string>());
        Assert.Equal("04 Procedure 2 — Create a cluster › B. Details", p1["payload"]!["sectionTitle"]!.GetValue<string>());
        Assert.Equal("04 Procedure 2 — Create a cluster", p1["payload"]!["sectionFamily"]!.GetValue<string>());
        Assert.Equal(3, p1["payload"]!["chunkIndex"]!.GetValue<int>());
        Assert.Equal(5, p1["payload"]!["startPage"]!.GetValue<int>());
        Assert.Equal(6, p1["payload"]!["endPage"]!.GetValue<int>());
        Assert.True(p1["payload"]!["hasGemini"]!.GetValue<bool>());
        Assert.Equal([101, 102], p1["payload"]!["imageIds"]!.AsArray().Select(n => n!.GetValue<int>()).ToList());
        Assert.Null(p1["payload"]!["chunkText"]);

        var p2 = batch1[1]!;
        Assert.Equal(43UL, p2["id"]!.GetValue<ulong>());
        Assert.NotNull(p2["vector"]!["mock"]);
        Assert.Null(p2["vector"]!["gemini"]);
        Assert.False(p2["payload"]!["hasGemini"]!.GetValue<bool>());
    }

    [Fact]
    public async Task QueryAsync_sends_using_filter_limit_and_parses_scored_hits()
    {
        const string qdrantReply = """
            {
              "result": {
                "points": [
                  {
                    "id": 99,
                    "version": 1,
                    "score": 0.875,
                    "payload": {
                      "projectId": 2,
                      "moduleId": 15,
                      "moduleName": "Cluster Master",
                      "documentName": "Cluster Master - SOP.pdf",
                      "sectionTitle": "04 Procedure 2 — Create a cluster › C. Store mapping",
                      "sectionFamily": "04 Procedure 2 — Create a cluster",
                      "chunkIndex": 7,
                      "startPage": 6,
                      "endPage": 7,
                      "hasGemini": true,
                      "imageIds": [501, 502]
                    }
                  }
                ]
              },
              "status": "ok"
            }
            """;
        var (svc, handler) = CreateService((_, _) => JsonResponse(HttpStatusCode.OK, qdrantReply));

        var hits = await svc.QueryAsync([0.12f, 0.34f], "gemini", projectId: 2, moduleId: 15, limit: 40);

        var req = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("/collections/tars_brd_chunks/points/query", req.Uri.AbsolutePath);

        var body = JsonNode.Parse(req.Body)!;
        Assert.Equal("gemini", body["using"]!.GetValue<string>());
        Assert.Equal(40, body["limit"]!.GetValue<int>());
        Assert.True(body["with_payload"]!.GetValue<bool>());
        Assert.Equal(2, body["query"]!.AsArray().Count);

        var must = body["filter"]!["must"]!.AsArray();
        Assert.Equal(2, must.Count);
        Assert.Equal("projectId", must[0]!["key"]!.GetValue<string>());
        Assert.Equal(2, must[0]!["match"]!["value"]!.GetValue<int>());
        Assert.Equal("moduleId", must[1]!["key"]!.GetValue<string>());
        Assert.Equal(15, must[1]!["match"]!["value"]!.GetValue<int>());

        var hit = Assert.Single(hits);
        Assert.Equal(99, hit.ChunkId);
        Assert.Equal(0.875, hit.Score, 6);
        Assert.Equal(2, hit.ProjectId);
        Assert.Equal(15, hit.ModuleId);
        Assert.Equal("Cluster Master", hit.ModuleName);
        Assert.Equal("Cluster Master - SOP.pdf", hit.DocumentName);
        Assert.Equal("04 Procedure 2 — Create a cluster › C. Store mapping", hit.SectionTitle);
        Assert.Equal("04 Procedure 2 — Create a cluster", hit.SectionFamily);
        Assert.Equal(7, hit.ChunkIndex);
        Assert.Equal(6, hit.StartPage);
        Assert.Equal(7, hit.EndPage);
        Assert.True(hit.HasGemini);
        Assert.Equal([501, 502], hit.ImageIds);
    }

    [Fact]
    public async Task Delete_UpdateModuleName_and_Count_send_expected_filter_payloads()
    {
        var (svc, handler) = CreateService((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/points/count", StringComparison.Ordinal))
                return JsonResponse(HttpStatusCode.OK, """{"result":{"count":123},"status":"ok"}""");
            return JsonResponse(HttpStatusCode.OK, """{"result":{"operation_id":1,"status":"completed"},"status":"ok"}""");
        });

        await svc.DeleteByDocumentAsync(15, "Cluster Master - SOP.pdf");
        await svc.DeleteByModuleAsync(15);
        await svc.DeleteByProjectAsync(2);
        await svc.UpdateModuleNameAsync(15, "Cluster Admin");
        var count = await svc.CountAsync();

        Assert.Equal(123L, count);
        Assert.Equal(5, handler.Requests.Count);

        // 1. DeleteByDocumentAsync
        var docDel = handler.Requests[0];
        Assert.Equal("/collections/tars_brd_chunks/points/delete", docDel.Uri.AbsolutePath);
        Assert.Equal("?wait=true", docDel.Uri.Query);
        var docMust = JsonNode.Parse(docDel.Body)!["filter"]!["must"]!.AsArray();
        Assert.Equal(2, docMust.Count);
        Assert.Equal("moduleId", docMust[0]!["key"]!.GetValue<string>());
        Assert.Equal(15, docMust[0]!["match"]!["value"]!.GetValue<int>());
        Assert.Equal("documentName", docMust[1]!["key"]!.GetValue<string>());
        Assert.Equal("Cluster Master - SOP.pdf", docMust[1]!["match"]!["value"]!.GetValue<string>());

        // 2. DeleteByModuleAsync
        var modDel = handler.Requests[1];
        Assert.Equal("/collections/tars_brd_chunks/points/delete", modDel.Uri.AbsolutePath);
        var modMust = JsonNode.Parse(modDel.Body)!["filter"]!["must"]!.AsArray();
        Assert.Single(modMust);
        Assert.Equal("moduleId", modMust[0]!["key"]!.GetValue<string>());
        Assert.Equal(15, modMust[0]!["match"]!["value"]!.GetValue<int>());

        // 3. DeleteByProjectAsync
        var projDel = handler.Requests[2];
        Assert.Equal("/collections/tars_brd_chunks/points/delete", projDel.Uri.AbsolutePath);
        var projMust = JsonNode.Parse(projDel.Body)!["filter"]!["must"]!.AsArray();
        Assert.Single(projMust);
        Assert.Equal("projectId", projMust[0]!["key"]!.GetValue<string>());
        Assert.Equal(2, projMust[0]!["match"]!["value"]!.GetValue<int>());

        // 4. UpdateModuleNameAsync
        var upd = handler.Requests[3];
        Assert.Equal("/collections/tars_brd_chunks/points/payload", upd.Uri.AbsolutePath);
        Assert.Equal("?wait=true", upd.Uri.Query);
        var updJson = JsonNode.Parse(upd.Body)!;
        Assert.Equal("Cluster Admin", updJson["payload"]!["moduleName"]!.GetValue<string>());
        Assert.Equal("moduleId", updJson["filter"]!["must"]![0]!["key"]!.GetValue<string>());
        Assert.Equal(15, updJson["filter"]!["must"]![0]!["match"]!["value"]!.GetValue<int>());

        // 5. CountAsync
        var cnt = handler.Requests[4];
        Assert.Equal("/collections/tars_brd_chunks/points/count", cnt.Uri.AbsolutePath);
        Assert.True(JsonNode.Parse(cnt.Body)!["exact"]!.GetValue<bool>());
    }

    [Fact]
    public void QdrantOptions_and_SectionFamilyOf_have_expected_defaults()
    {
        var opts = new QdrantOptions();
        Assert.False(opts.Enabled);
        Assert.Equal("http://localhost:6333", opts.BaseUrl);
        Assert.Equal("", opts.ApiKey);
        Assert.Equal("tars_brd_chunks", opts.CollectionName);
        Assert.Equal(10, opts.TimeoutSeconds);

        Assert.Equal("04 Procedure 2 — Create a cluster", QdrantVectorService.SectionFamilyOf("04 Procedure 2 — Create a cluster › C. Store mapping"));
        Assert.Equal("Overview", QdrantVectorService.SectionFamilyOf("Overview"));
        Assert.Equal("", QdrantVectorService.SectionFamilyOf(null));
    }

    [Fact]
    public async Task QueryAsync_omits_filter_when_null_and_supports_hasGemini_filter()
    {
        var (svc, handler) = CreateService((_, _) =>
            JsonResponse(HttpStatusCode.OK, """{"result":{"points":[]},"status":"ok"}"""));

        var empty = await svc.QueryAsync([0.1f], "mock", projectId: null, moduleId: null, limit: 5);
        Assert.Empty(empty);
        var req1 = JsonNode.Parse(handler.Requests[0].Body)!;
        Assert.Null(req1["filter"]);
        Assert.Equal("mock", req1["using"]!.GetValue<string>());

        await svc.QueryAsync([0.1f], "mock", projectId: 3, moduleId: null, limit: 10, hasGemini: false);
        var req2 = JsonNode.Parse(handler.Requests[1].Body)!;
        var must = req2["filter"]!["must"]!.AsArray();
        Assert.Equal(2, must.Count);
        Assert.Equal("projectId", must[0]!["key"]!.GetValue<string>());
        Assert.Equal(3, must[0]!["match"]!["value"]!.GetValue<int>());
        Assert.Equal("hasGemini", must[1]!["key"]!.GetValue<string>());
        Assert.False(must[1]!["match"]!["value"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Non_success_response_throws_HttpRequestException()
    {
        var (svc, _) = CreateService((_, _) =>
            JsonResponse(HttpStatusCode.BadRequest, """{"status":{"error":"Bad vector dimension"}}"""));

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => svc.CountAsync());
        Assert.Contains("400", ex.Message);
    }

    [Fact]
    public void TitleBonusFor_gives_higher_bonus_to_rare_matching_section_terms()
    {
        var meta = new ProjectSearchMeta
        {
            HasChunks = true,
            Vocabulary = new Dictionary<string, int>(),
            Documents = [],
            ModuleTitleTerms = new HashSet<string>(),
            TitleCount = 3,
            TitleDf = new Dictionary<string, int>
            {
                ["clust"] = 3,
                ["statu"] = 1,
                ["creat"] = 1
            },
            SectionTitleTerms = new Dictionary<(string?, string?), HashSet<string>>
            {
                [("Cluster.pdf", "Cluster Overview")] = ["clust", "overv"],
                [("Cluster.pdf", "Cluster Status Lifecycle")] = ["clust", "statu", "lifec"],
                [("Cluster.pdf", "Create Cluster")] = ["clust", "creat"]
            }
        };

        var bonus = ProjectSearchMetaCache.TitleBonusFor(meta, "What are the cluster statuses?", 0.08);
        var bOverview = bonus("Cluster.pdf", "Cluster Overview");
        var bStatus = bonus("Cluster.pdf", "Cluster Status Lifecycle");
        Assert.True(bStatus > bOverview);
        Assert.Equal(0.08, bStatus, 6);
    }

    [Fact]
    public async Task GetDocumentGeminiVectorsAsync_scrolls_pages_and_parses_vectors()
    {
        var page = 0;
        var (svc, handler) = CreateService((_, _) =>
        {
            page++;
            if (page == 1)
                return JsonResponse(HttpStatusCode.OK, """
                    {"result":{"points":[{"id":10,"vector":{"gemini":[0.1,0.2]}}],"next_page_offset":11},"status":"ok"}
                    """);
            return JsonResponse(HttpStatusCode.OK, """
                {"result":{"points":[{"id":11,"vector":{"gemini":[0.3,0.4]}}],"next_page_offset":null},"status":"ok"}
                """);
        });

        var vectors = await svc.GetDocumentGeminiVectorsAsync(16, "Territory Requisition - SOP.pdf");

        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, r => Assert.Equal("/collections/tars_brd_chunks/points/scroll", r.Uri.AbsolutePath));

        var req1 = JsonNode.Parse(handler.Requests[0].Body)!;
        Assert.Null(req1["offset"]);
        Assert.False(req1["with_payload"]!.GetValue<bool>());
        Assert.Equal("gemini", Assert.Single(req1["with_vector"]!.AsArray())!.GetValue<string>());
        var must = req1["filter"]!["must"]!.AsArray();
        Assert.Equal(3, must.Count);
        Assert.Equal(16, must[0]!["match"]!["value"]!.GetValue<int>());
        Assert.Equal("Territory Requisition - SOP.pdf", must[1]!["match"]!["value"]!.GetValue<string>());
        Assert.True(must[2]!["match"]!["value"]!.GetValue<bool>());

        var req2 = JsonNode.Parse(handler.Requests[1].Body)!;
        Assert.Equal(11, req2["offset"]!.GetValue<int>());

        Assert.Equal(2, vectors.Count);
        Assert.Equal([0.1f, 0.2f], vectors[10]);
        Assert.Equal([0.3f, 0.4f], vectors[11]);
    }
}
