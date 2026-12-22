using System.Net;
using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Tars.Api.Controllers;
using Tars.Api.Middleware;
using Tars.Application.DTOs.Chat;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Domain.Entities;
using Tars.Domain.Exceptions;
using Tars.Infrastructure.External.Supabase;
using Tars.Infrastructure.Persistence;
using Tars.Infrastructure.Security;

namespace Tars.Api.Tests;

/// <summary>Spec open-source-voice-agent.md.</summary>
public sealed class OpenSourceAgentTests
{
    [Theory]
    [InlineData("postgresql://postgres.ref:pw@pool.example.com:6000/mydb", "pool.example.com", 6000, "mydb", "postgres.ref", "pw")]
    [InlineData("postgres://postgres:p%40ss@db.example.com/postgres?sslmode=require", "db.example.com", 5432, "postgres", "postgres", "p@ss")]
    [InlineData("postgresql://postgres.ref:a#b/c?d@e:f@pool.example.com:5432/postgres", "pool.example.com", 5432, "postgres", "postgres.ref", "a#b/c?d@e:f")]
    public void Supabase_uri_becomes_an_npgsql_connection_string(string uri, string host, int port, string db, string user, string password)
    {
        var csb = new NpgsqlConnectionStringBuilder(SupabaseConnectionInput.NormalizeConnectionString(uri));
        Assert.Equal((host, port, db, user, password), (csb.Host, csb.Port, csb.Database, csb.Username, csb.Password));
    }

    [Theory]
    [InlineData("postgresql://postgres.ref:[YOUR-PASSWORD]@pool.example.com:5432/postgres")]
    [InlineData("postgresql://pool.example.com:5432/postgres")]
    [InlineData("https://ref.supabase.co")]
    [InlineData("Username=u;Password=p")]
    [InlineData("nonsense")]
    public void Unusable_connection_strings_are_refused(string value) =>
        Assert.Throws<DomainException>(() => SupabaseConnectionInput.NormalizeConnectionString(value));

    [Fact]
    public void Only_keys_that_can_manage_storage_are_accepted()
    {
        static string Jwt(string role) => $"h.{Convert.ToBase64String(Encoding.UTF8.GetBytes($$"""{"role":"{{role}}"}""")).TrimEnd('=')}.s";

        Assert.Null(SupabaseConnectionInput.KeyProblem("sb_secret_abc"));
        Assert.Null(SupabaseConnectionInput.KeyProblem(Jwt("service_role")));
        Assert.Contains("anon", SupabaseConnectionInput.KeyProblem(Jwt("anon")));
        Assert.Contains("publishable", SupabaseConnectionInput.KeyProblem("sb_publishable_abc"));
        Assert.NotNull(SupabaseConnectionInput.KeyProblem("hello"));
    }

    [Fact]
    public void Saved_connection_wins_over_env_survives_a_restart_and_can_be_removed()
    {
        var dir = Directory.CreateTempSubdirectory("tars-store-");
        try
        {
            var path = Path.Combine(dir.FullName, "keys", "supabase.connection");
            var protection = DataProtectionProvider.Create(new DirectoryInfo(dir.FullName));
            SupabaseConnectionStore NewStore() => new(path, protection, NullLogger<SupabaseConnectionStore>.Instance);

            NewStore().Save(new("https://saved.supabase.co", "sb_secret_saved", "Host=saved.example.com;Username=u;Password=topsecret"));
            Assert.DoesNotContain("topsecret", File.ReadAllText(path));

            var options = Options.Create(new SupabaseOptions());
            using var db = new DbConnectionFactory(Config("Host=env.example.com;Username=u"), NewStore(), options);
            Assert.True(db.UsesSavedConnection);
            Assert.Equal("saved.example.com", db.ConnectionHost);
            Assert.Equal("https://saved.supabase.co", options.Value.ResolvedUrl);

            db.Use(null);
            Assert.False(db.UsesSavedConnection);
            Assert.Equal("env.example.com", db.ConnectionHost);

            File.WriteAllText(path, "corrupt");
            Assert.Null(NewStore().Load());
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void A_broken_env_connection_does_not_stop_startup_and_queries_answer_503()
    {
        using var db = new DbConnectionFactory(Config("nonsense"));
        Assert.False(db.IsConfigured);
        Assert.Equal(503, Assert.Throws<DomainException>(() => db.Create()).StatusCode);
    }

    [Theory]
    [InlineData("127.0.0.1", "localhost:5055", null, true)]
    [InlineData("::1", "[::1]:5055", null, true)]
    [InlineData("::ffff:127.0.0.1", "127.0.0.1:5055", null, true)]
    [InlineData("192.168.1.20", "localhost:5055", null, false)]
    [InlineData("127.0.0.1", "localhost:5055", "203.0.113.9", false)]
    [InlineData("127.0.0.1", "evil.example.com", null, false)]
    public async Task Studio_routes_answer_only_this_machine(string ip, string host, string? forwardedFor, bool allowed)
    {
        async Task<int> Get(string path, AppOptions app)
        {
            var ctx = new DefaultHttpContext();
            ctx.Connection.RemoteIpAddress = IPAddress.Parse(ip);
            ctx.Request.Host = new HostString(host);
            ctx.Request.Path = path;
            if (forwardedFor is not null) ctx.Request.Headers["X-Forwarded-For"] = forwardedFor;
            await new StudioAccessMiddleware(_ => Task.CompletedTask, Options.Create(app)).InvokeAsync(ctx);
            return ctx.Response.StatusCode;
        }

        Assert.Equal(allowed ? 200 : 403, await Get("/api/projects/1/api-key", new AppOptions()));
        Assert.Equal(200, await Get("/api/v1/projects/x/chat/stream", new AppOptions()));
        Assert.Equal(200, await Get("/api/projects", new AppOptions { AllowRemoteStudio = true }));
    }

    [Fact]
    public void Streaming_is_the_only_public_endpoint_besides_signed_links()
    {
        var routes = typeof(ProjectChatbotController).GetMethods()
            .SelectMany(m => m.GetCustomAttributes<HttpMethodAttribute>()).Select(a => a.Template).Order();
        Assert.Equal(["doc-images/{token}", "documents/{token}", "projects/{projectCode}/chat/stream"], routes);
    }

    [Theory]
    [InlineData(true, true, false, "done,audio")]
    [InlineData(true, true, true, "done,audio_error")]
    [InlineData(true, false, false, "done")]
    [InlineData(false, true, false, "done")]
    public async Task Audio_follows_done_only_when_asked_for_and_grounded(bool voice, bool inScope, bool ttsFails, string expected)
    {
        var answer = new ChatResponseDto(Guid.NewGuid(), 7, inScope, "", "Hi", [], [], [], [], "m", "Balanced", new(0, 0, 0), 1);
        var controller = new ProjectChatbotController(
            Stub<IProjectRepository>.Create(_ => Task.FromResult<Project?>(new Project { ProjectCode = "p", IsActive = true, ProjectApiKeyHash = "h" })),
            null!, null!, null!, null!,
            Stub<IProjectKeyService>.Create(_ => true),
            Stub<IChatRagService>.Create(_ => Task.FromResult(answer)),
            Stub<INarrationService>.Create(_ => ttsFails
                ? Task.FromException<NarrationDto>(new DomainException("no credits", 502))
                : Task.FromResult(new NarrationDto(7, "AAA", "audio/mpeg", 1, []))),
            Options.Create(new AppOptions()),
            NullLogger<ProjectChatbotController>.Instance);
        var ctx = new DefaultHttpContext();
        ctx.Request.Headers["X-Project-Api-Key"] = "tars_pk_x";
        ctx.Response.Body = new MemoryStream();
        controller.ControllerContext = new ControllerContext { HttpContext = ctx };

        await controller.ChatStream("p", new ChatRequestDto { Question = "How?", Voice = voice }, default);

        var body = Encoding.UTF8.GetString(((MemoryStream)ctx.Response.Body).ToArray());
        Assert.Equal(expected, string.Join(",", body.Split('\n').Where(l => l.StartsWith("event: ")).Select(l => l[7..])));
    }

    [Fact]
    public async Task The_playground_header_does_not_replace_the_key_for_remote_callers()
    {
        var controller = new ProjectChatbotController(
            Stub<IProjectRepository>.Create(_ => Task.FromResult<Project?>(new Project { ProjectCode = "p", IsActive = true })),
            null!, null!, null!, null!, null!, null!, null!, Options.Create(new AppOptions()), NullLogger<ProjectChatbotController>.Instance);
        var ctx = new DefaultHttpContext();
        ctx.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.9");
        ctx.Request.Headers["X-Tars-Playground"] = "1";
        controller.ControllerContext = new ControllerContext { HttpContext = ctx };

        var result = await controller.ChatStream("p", new ChatRequestDto { Question = "How?" }, default);

        Assert.Equal(401, Assert.IsType<ObjectResult>(result).StatusCode);
    }

    private static IConfiguration Config(string connectionString) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = connectionString })
        .Build();

    public class Stub<T> : DispatchProxy where T : class
    {
        private Func<MethodInfo, object?> _reply = null!;

        public static T Create(Func<MethodInfo, object?> reply)
        {
            var proxy = Create<T, Stub<T>>();
            ((Stub<T>)(object)proxy)._reply = reply;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args) => _reply(method!);
    }
}
