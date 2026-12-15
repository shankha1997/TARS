using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tars.Application.Options;
using Tars.Infrastructure.External.Supabase;
using Tars.Infrastructure.Persistence;

namespace Tars.Api.Tests;

public class SupabaseIntegrationTests
{
    private sealed record RecordedHttp(HttpMethod Method, Uri Uri, string? ApiKey, string? Auth, string? Upsert, string? ContentType, byte[] Body);

    private sealed class StubHttpHandler(Func<HttpRequestMessage, byte[], HttpResponseMessage> fn) : HttpMessageHandler
    {
        public List<RecordedHttp> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var bytes = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(ct);
            var apiKey = request.Headers.TryGetValues("apikey", out var k) ? k.FirstOrDefault() : null;
            var auth = request.Headers.Authorization?.ToString();
            var upsert = request.Headers.TryGetValues("x-upsert", out var u) ? u.FirstOrDefault() : null;
            var ctHeader = request.Content?.Headers.ContentType?.MediaType;
            Requests.Add(new RecordedHttp(request.Method, request.RequestUri!, apiKey, auth, upsert, ctHeader, bytes));
            return fn(request, bytes);
        }
    }

    private sealed class SingleHttpFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    [Fact]
    public void PgVectorService_formats_and_parses_vectors_round_trip()
    {
        var input = new[] { 0.125f, -0.5f, 1.25f, float.NaN };
        var formatted = PgVectorService.FormatVector(input);
        Assert.Equal("[0.125,-0.5,1.25,0]", formatted);

        var parsed = PgVectorService.ParseVector(formatted);
        Assert.Equal([0.125f, -0.5f, 1.25f, 0f], parsed);
        Assert.Empty(PgVectorService.ParseVector(null));
        Assert.Empty(PgVectorService.ParseVector("not-a-vector"));
    }

    [Fact]
    public void SupabaseStorageService_builds_safe_ascii_object_paths()
    {
        var docPath = SupabaseStorageService.BuildDocumentObjectPath(3, 12, "../../Cluster Master - SOP (v2).pdf");
        Assert.StartsWith("projects/3/modules/12/", docPath);
        Assert.EndsWith(".pdf", docPath);
        Assert.DoesNotContain(" ", docPath);
        Assert.DoesNotContain("..", docPath);

        var imgPath = SupabaseStorageService.BuildImageObjectPath(3, 12, "Guide.docx", 4, 2, "abcdef1234567890", "image/jpeg");
        Assert.StartsWith("projects/3/modules/12/images/", imgPath);
        Assert.EndsWith("/p4_f2_abcdef123456.jpg", imgPath);
    }

    [Fact]
    public async Task SupabaseStorageService_sends_expected_headers_and_rest_paths_for_sb_secret()
    {
        var handler = new StubHttpHandler((req, _) =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath.EndsWith("/missing.pdf", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{"error":"not_found"}""") };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3, 4]) };
        });

        var storage = new SupabaseStorageService(
            new SingleHttpFactory(new HttpClient(handler)),
            Options.Create(new SupabaseOptions
            {
                Url = "https://example.supabase.co",
                ServiceRoleKey = "sb_secret_test_key_12345",
                FilesBucket = "tars-files",
                ImagesBucket = "tars-images"
            }),
            NullLogger<SupabaseStorageService>.Instance);

        await storage.UploadAsync("tars-files", "projects/1/modules/2/doc.pdf", [9, 8, 7], "application/pdf");
        var downloaded = await storage.DownloadAsync("tars-files", "projects/1/modules/2/doc.pdf");
        var missing = await storage.DownloadAsync("tars-files", "projects/1/modules/2/missing.pdf");
        await storage.DeleteAsync("tars-files", ["projects/1/modules/2/doc.pdf"]);

        Assert.Equal(new byte[] { 1, 2, 3, 4 }, downloaded);
        Assert.Null(missing);
        Assert.Equal(4, handler.Requests.Count);

        var up = handler.Requests[0];
        Assert.Equal(HttpMethod.Post, up.Method);
        Assert.Equal("/storage/v1/object/tars-files/projects/1/modules/2/doc.pdf", up.Uri.AbsolutePath);
        Assert.Equal("sb_secret_test_key_12345", up.ApiKey);
        Assert.Null(up.Auth); // sb_secret_ keys rely on apikey gateway translation rather than Bearer JWT
        Assert.Equal("true", up.Upsert);
        Assert.Equal("application/pdf", up.ContentType);

        var del = handler.Requests[3];
        Assert.Equal(HttpMethod.Delete, del.Method);
        Assert.Equal("/storage/v1/object/tars-files", del.Uri.AbsolutePath);
        var delJson = JsonNode.Parse(Encoding.UTF8.GetString(del.Body));
        Assert.Equal("projects/1/modules/2/doc.pdf", delJson?["prefixes"]?[0]?.GetValue<string>());
    }
}
