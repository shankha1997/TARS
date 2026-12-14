using System.Threading.RateLimiting;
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
builder.Services.Configure<QdrantOptions>(cfg.GetSection(QdrantOptions.Section));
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
builder.Services.AddSwaggerGen(o => o.SwaggerDoc("v1", new()
{
    Title = "TARS Chatbot API Studio",
    Version = "v1",
    Description = "Zero-hallucination Multi-Project AI Chatbot API Studio with Qdrant Cloud vector retrieval, SOP/BRD visual evidence, usage telemetry, and chat history."
}));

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
app.UseSwaggerUI();
app.MapControllers();
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

app.Logger.LogInformation("TARS Chatbot API Studio on {Api} · Swagger {Api}/swagger · UI {Ui}", appOptions.Api, appOptions.Api, appOptions.Frontend);
app.Run();
