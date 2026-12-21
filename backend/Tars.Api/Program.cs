using System.Reflection;
using System.Threading.RateLimiting;
using Microsoft.OpenApi;
using Tars.Api.Controllers;
using Tars.Api.Middleware;
using Tars.Application;
using Tars.Application.Options;
using Tars.Infrastructure;
using Tars.Infrastructure.Configuration;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;

// Precedence: appsettings*.json < UserSecrets (Development) < .env < real Environment Variables < CommandLine.
if (builder.Environment.IsDevelopment())
{
    cfg.AddUserSecrets(typeof(Program).Assembly, optional: true);
}

DotEnvLoader.Load(cfg, builder.Environment.ContentRootPath);
cfg.AddEnvironmentVariables();
cfg.AddCommandLine(args);

builder.Services.Configure<GeminiOptions>(cfg.GetSection(GeminiOptions.Section));
builder.Services.Configure<AppOptions>(cfg.GetSection(AppOptions.Section));
builder.Services.Configure<KnowledgeOptions>(cfg.GetSection(KnowledgeOptions.Section));
builder.Services.Configure<SupabaseOptions>(cfg.GetSection(SupabaseOptions.Section));
builder.Services.Configure<ElevenLabsOptions>(cfg.GetSection(ElevenLabsOptions.Section));
var knowledgeOptions = cfg.GetSection(KnowledgeOptions.Section).Get<KnowledgeOptions>() ?? new KnowledgeOptions();
var appOptions = cfg.GetSection(AppOptions.Section).Get<AppOptions>() ?? new AppOptions();
builder.WebHost.UseUrls(appOptions.Api);

var allowed = new HashSet<string>(appOptions.AllowedCorsOrigins.Select(o => o.TrimEnd('/')), StringComparer.OrdinalIgnoreCase);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .SetIsOriginAllowed(origin => allowed.Contains(origin.TrimEnd('/')) ||
                                  (Uri.TryCreate(origin, UriKind.Absolute, out var u) && (u.IsLoopback || u.Host.EndsWith(".localhost"))))
    .AllowAnyHeader().AllowAnyMethod().WithExposedHeaders("Location")));

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o =>
{
    o.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "TARS Chatbot API Studio",
        Version = "v1",
        Description = "Zero-hallucination Multi-Project AI Chatbot API Studio backed by Supabase PostgreSQL, pgvector retrieval, Supabase Storage, usage telemetry, and chat history."
    });

    var xmlPath = Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml");
    if (File.Exists(xmlPath))
        o.IncludeXmlComments(xmlPath, includeControllerXmlComments: true);

    o.AddSecurityDefinition("ProjectApiKey", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.ApiKey,
        In = ParameterLocation.Header,
        Name = "X-Project-Api-Key",
        Description = "Project API key (tars_pk_...) required for /api/v1/projects/{projectCode}/chat endpoints."
    });

    o.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("ProjectApiKey", document, null)] = []
    });
});

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(ProjectChatbotController.ChatRateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = Math.Max(1, knowledgeOptions.RateLimitPerMinute), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy(ProjectChatbotController.ImageRateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.ContentType = "application/json";
        await ctx.HttpContext.Response.WriteAsJsonAsync(new ApiError("Rate limit exceeded. Please wait a minute and try again."), ct);
    };
});

builder.Services.AddApplication();
builder.Services.AddInfrastructure(cfg, builder.Environment);

var app = builder.Build();

app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseCors();
app.UseRateLimiter();
app.UseSwagger();
app.UseSwaggerUI(o =>
{
    o.SwaggerEndpoint("/swagger/v1/swagger.json", "TARS Chatbot API Studio v1");
    o.RoutePrefix = "swagger";
    o.DocumentTitle = "TARS Chatbot API Studio — Swagger UI";
    o.DisplayRequestDuration();
});
app.MapControllers();
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

app.Logger.LogInformation("TARS Chatbot API Studio on {Api} · Swagger {Api}/swagger · UI {Ui}", appOptions.Api, appOptions.Api, appOptions.Frontend);
app.Run();
