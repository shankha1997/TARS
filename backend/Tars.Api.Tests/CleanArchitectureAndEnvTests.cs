using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Tars.Api.Controllers;
using Tars.Api.Middleware;
using Tars.Application;
using Tars.Domain.Entities;
using Tars.Domain.Exceptions;
using Tars.Infrastructure;
using Tars.Infrastructure.Configuration;

namespace Tars.Api.Tests;

public class CleanArchitectureAndEnvTests
{
    [Fact]
    public void CleanArchitecture_dependency_boundaries_are_strictly_enforced()
    {
        var domainRefs = typeof(Project).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToHashSet();
        var appRefs = typeof(Tars.Application.DependencyInjection).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToHashSet();
        var infraRefs = typeof(Tars.Infrastructure.DependencyInjection).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToHashSet();
        var apiRefs = typeof(Program).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToHashSet();

        // Domain has zero external or sibling project references.
        Assert.DoesNotContain("Tars.Application", domainRefs);
        Assert.DoesNotContain("Tars.Infrastructure", domainRefs);
        Assert.DoesNotContain("Tars.Api", domainRefs);
        Assert.DoesNotContain("Dapper", domainRefs);
        Assert.DoesNotContain("Npgsql", domainRefs);
        Assert.DoesNotContain("Microsoft.Data.SqlClient", domainRefs);
        Assert.DoesNotContain("PdfPig", domainRefs);
        Assert.DoesNotContain("DocumentFormat.OpenXml", domainRefs);

        // Application depends only on Domain + lightweight Microsoft abstractions.
        Assert.Contains("Tars.Domain", appRefs);
        Assert.DoesNotContain("Tars.Infrastructure", appRefs);
        Assert.DoesNotContain("Tars.Api", appRefs);
        Assert.DoesNotContain("Dapper", appRefs);
        Assert.DoesNotContain("Npgsql", appRefs);
        Assert.DoesNotContain("Microsoft.Data.SqlClient", appRefs);
        Assert.DoesNotContain("PdfPig", appRefs);
        Assert.DoesNotContain("DocumentFormat.OpenXml", appRefs);

        // Infrastructure uses Npgsql (Supabase PostgreSQL) and zero SQL Server client.
        Assert.Contains("Npgsql", infraRefs);
        Assert.DoesNotContain("Microsoft.Data.SqlClient", infraRefs);

        // Presentation/API does not pull persistence or document-parsing packages directly.
        Assert.DoesNotContain("Dapper", apiRefs);
        Assert.DoesNotContain("Npgsql", apiRefs);
        Assert.DoesNotContain("Microsoft.Data.SqlClient", apiRefs);
        Assert.DoesNotContain("PdfPig", apiRefs);
        Assert.DoesNotContain("DocumentFormat.OpenXml", apiRefs);
    }

    [Fact]
    public void DotEnvLoader_parses_supabase_connection_strings_quoted_values_and_comments()
    {
        var parsed = DotEnvLoader.ParseLines(
        [
            "# Comment line",
            "",
            "CONNECTION_STRING=\"Host=aws-1-eu-west-1.pooler.supabase.com;Port=5432;Database=postgres;Username=postgres.ref;Password=pw;SSL Mode=Require;\"",
            "export GEMINI_API_KEY='test-key-123'",
            "SUPABASE_URL=https://example.supabase.co # inline comment",
            "APP_HMAC_SECRET=\"\""
        ]);

        Assert.Equal("Host=aws-1-eu-west-1.pooler.supabase.com;Port=5432;Database=postgres;Username=postgres.ref;Password=pw;SSL Mode=Require;", parsed["CONNECTION_STRING"]);
        Assert.Equal("test-key-123", parsed["GEMINI_API_KEY"]);
        Assert.Equal("https://example.supabase.co", parsed["SUPABASE_URL"]);
        Assert.Equal("", parsed["APP_HMAC_SECRET"]);
    }

    [Theory]
    [InlineData(404, typeof(NotFoundException))]
    [InlineData(409, typeof(ConflictException))]
    [InlineData(401, typeof(UnauthorizedApiKeyException))]
    [InlineData(400, typeof(BrdReadException))]
    public async Task ExceptionHandlingMiddleware_maps_domain_exceptions_to_ApiError(int expectedStatus, Type exceptionType)
    {
        var ex = (Exception)Activator.CreateInstance(exceptionType, "Something failed")!;
        var mw = new ExceptionHandlingMiddleware(_ => throw ex, NullLogger<ExceptionHandlingMiddleware>.Instance);
        var ctx = new DefaultHttpContext();
        ctx.Response.Body = new MemoryStream();

        await mw.InvokeAsync(ctx);

        Assert.Equal(expectedStatus, ctx.Response.StatusCode);
        ctx.Response.Body.Position = 0;
        var err = await JsonSerializer.DeserializeAsync<ApiError>(ctx.Response.Body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal("Something failed", err?.Error);
    }
}
