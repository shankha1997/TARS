using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Tars.Api.Controllers;
using Tars.Api.Data;
using Tars.Api.Models;
using Tars.Api.Services;
using Tars.Api.Services.Brd;
using Tars.Api.Workers;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;

if (!builder.Environment.IsDevelopment())
{
    cfg.AddUserSecrets(typeof(Program).Assembly, optional: true);
    cfg.AddEnvironmentVariables();
    cfg.AddCommandLine(args);
}

builder.Services.Configure<GeminiOptions>(cfg.GetSection(GeminiOptions.Section));
builder.Services.Configure<AppOptions>(cfg.GetSection(AppOptions.Section));
builder.Services.Configure<KnowledgeOptions>(cfg.GetSection(KnowledgeOptions.Section));
builder.Services.Configure<QdrantOptions>(cfg.GetSection(QdrantOptions.Section));
var knowledgeOptions = cfg.GetSection(KnowledgeOptions.Section).Get<KnowledgeOptions>() ?? new KnowledgeOptions();
var appOptions = cfg.GetSection(AppOptions.Section).Get<AppOptions>() ?? new AppOptions();
var qdrantOptions = cfg.GetSection(QdrantOptions.Section).Get<QdrantOptions>() ?? new QdrantOptions();
var (_, qdrantEndpoint, _, _, qdrantTimeout) = qdrantOptions.Resolve(cfg);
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

builder.Services.AddHttpClient(GeminiClientService.HttpClientName, c => c.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddHttpClient(QdrantVectorService.HttpClientName, c =>
{
    if (Uri.TryCreate(qdrantEndpoint, UriKind.Absolute, out var qUri))
        c.BaseAddress = new Uri(qUri.AbsoluteUri.TrimEnd('/') + "/");
    c.Timeout = TimeSpan.FromSeconds(Math.Max(2, qdrantTimeout));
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

// Preserve SetApplicationName("SupportAgent") so existing DPAPI keys in ./keys stay valid across restarts.
var dataProtection = builder.Services.AddDataProtection()
    .SetApplicationName("SupportAgent")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "keys")));
if (OperatingSystem.IsWindows()) dataProtection.ProtectKeysWithDpapi();

// Data
builder.Services.AddSingleton<IDbConnectionFactory, DbConnectionFactory>();
builder.Services.AddSingleton<AiSettingsRepository>();
builder.Services.AddSingleton<ProjectRepository>();
builder.Services.AddSingleton<ModuleRepository>();
builder.Services.AddSingleton<DocumentFileRepository>();
builder.Services.AddSingleton<DocumentImageRepository>();
builder.Services.AddSingleton<BrdUploadRepository>();
builder.Services.AddSingleton<ChatHistoryRepository>();
builder.Services.AddSingleton<UsageRepository>();
builder.Services.AddSingleton<DashboardRepository>();

// Services
builder.Services.AddSingleton<DocumentLinkService>(sp => new DocumentLinkService(sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AppOptions>>()));
builder.Services.AddSingleton<ProjectKeyService>();
builder.Services.AddSingleton<AiSettingsService>();
builder.Services.AddSingleton<QdrantSettingsService>();
builder.Services.AddSingleton<UsageTrackingService>();
builder.Services.AddSingleton<GeminiClientService>();
builder.Services.AddSingleton<BrdDocumentReader>();
builder.Services.AddSingleton<ProjectSearchMetaCache>();
builder.Services.AddSingleton<QdrantVectorService>();
builder.Services.AddSingleton<QdrantSyncService>();
builder.Services.AddSingleton<RagDocumentService>();
builder.Services.AddSingleton<ChatRagService>();

// Workers
builder.Services.AddHostedService<QdrantStartupService>();

var app = builder.Build();

app.UseCors();
app.UseRateLimiter();
app.UseSwagger();
app.UseSwaggerUI();
app.MapControllers();
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

app.Logger.LogInformation("TARS Chatbot API Studio on {Api} · Swagger {Api}/swagger · UI {Ui}", appOptions.Api, appOptions.Api, appOptions.Frontend);
app.Run();
