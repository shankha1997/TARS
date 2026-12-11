using Microsoft.AspNetCore.DataProtection;
using Tars.Api.Data;
using Tars.Api.Models;
using Tars.Api.Services;
using Tars.Api.Services.Brd;
using Tars.Api.Workers;
using Tars.Api.Controllers;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;

// Secrets live in dotnet user-secrets (or environment variables), never in appsettings.json.
// CreateBuilder only loads user-secrets in Development, and `dotnet run` here starts in Production
// (no launchSettings.json), so load them for every environment. Environment variables and
// command-line arguments are added again afterwards so they still win over user-secrets.
if (!builder.Environment.IsDevelopment())
{
    cfg.AddUserSecrets(typeof(Program).Assembly, optional: true);
    cfg.AddEnvironmentVariables();
    cfg.AddCommandLine(args);
}

builder.Services.Configure<GeminiOptions>(cfg.GetSection(GeminiOptions.Section));
builder.Services.Configure<MailOptions>(cfg.GetSection(MailOptions.Section));
builder.Services.Configure<AppOptions>(cfg.GetSection(AppOptions.Section));
builder.Services.Configure<KnowledgeOptions>(cfg.GetSection(KnowledgeOptions.Section));
builder.Services.Configure<QdrantOptions>(cfg.GetSection(QdrantOptions.Section));
var knowledgeOptions = cfg.GetSection(KnowledgeOptions.Section).Get<KnowledgeOptions>() ?? new KnowledgeOptions();
var appOptions = cfg.GetSection(AppOptions.Section).Get<AppOptions>() ?? new AppOptions();
var qdrantOptions = cfg.GetSection(QdrantOptions.Section).Get<QdrantOptions>() ?? new QdrantOptions();
builder.WebHost.UseUrls(appOptions.Api);

// CORS: configured origins (Support UI, HRMS) + any loopback origin for local development.
var allowed = new HashSet<string>(appOptions.AllowedCorsOrigins.Select(o => o.TrimEnd('/')), StringComparer.OrdinalIgnoreCase);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .SetIsOriginAllowed(origin => allowed.Contains(origin.TrimEnd('/')) ||
                                  (Uri.TryCreate(origin, UriKind.Absolute, out var u) && (u.IsLoopback || u.Host.EndsWith(".localhost"))))
    .AllowAnyHeader().AllowAnyMethod().WithExposedHeaders("Location")));

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o => o.SwaggerDoc("v1", new() { Title = "TARS API", Version = "v1", Description = "TARS: AI support, BRD/PRD triage and QA verification for HRMS applications." }));
builder.Services.AddHttpClient(GeminiClientService.HttpClientName, c => c.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddHttpClient(QdrantVectorService.HttpClientName, c =>
{
    var baseUrl = string.IsNullOrWhiteSpace(qdrantOptions.BaseUrl) ? "http://localhost:6333" : qdrantOptions.BaseUrl.TrimEnd('/') + "/";
    c.BaseAddress = new Uri(baseUrl);
    c.Timeout = TimeSpan.FromSeconds(Math.Max(1, qdrantOptions.TimeoutSeconds));
    if (!string.IsNullOrWhiteSpace(qdrantOptions.ApiKey))
        c.DefaultRequestHeaders.Add("api-key", qdrantOptions.ApiKey);
});

// Process-guide questions are public (like the intake), so each client IP gets a fixed budget per minute.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(KnowledgeController.RateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = Math.Max(1, knowledgeOptions.RateLimitPerMinute), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy(HrmsDocumentsController.ImageRateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.ContentType = "application/json";
        await ctx.HttpContext.Response.WriteAsJsonAsync(new ApiError("Too many questions in a short time. Please wait a minute and try again."), ct);
    };
});

// Encrypts reporter JWTs at rest. Keys live in ./keys (DPAPI-protected on Windows) so they survive restarts.
// The application name stays "SupportAgent" after the renames to Ethan and TARS on purpose: changing it would make
// every reporter token already stored in the database impossible to decrypt.
var dataProtection = builder.Services.AddDataProtection()
    .SetApplicationName("SupportAgent")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "keys")));
if (OperatingSystem.IsWindows()) dataProtection.ProtectKeysWithDpapi();

// Data
builder.Services.AddSingleton<IDbConnectionFactory, DbConnectionFactory>();
builder.Services.AddSingleton<TeamRepository>();
builder.Services.AddSingleton<ProjectRepository>();
builder.Services.AddSingleton<ModuleRepository>();
builder.Services.AddSingleton<DocumentFileRepository>();
builder.Services.AddSingleton<DocumentImageRepository>();
builder.Services.AddSingleton<DocumentLinkService>(sp => new DocumentLinkService(sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AppOptions>>()));
builder.Services.AddSingleton<BrdUploadRepository>();
builder.Services.AddSingleton<TicketRepository>();
builder.Services.AddSingleton<KnowledgeRepository>();

// Services
builder.Services.AddSingleton<HmacTokenService>();
builder.Services.AddSingleton<ReporterTokenService>();
builder.Services.AddSingleton<GeminiClientService>();
builder.Services.AddSingleton<BrdDocumentReader>();
builder.Services.AddSingleton<ProjectSearchMetaCache>();
builder.Services.AddSingleton<QdrantVectorService>();
builder.Services.AddSingleton<QdrantSyncService>();
builder.Services.AddSingleton<RagDocumentService>();
builder.Services.AddSingleton<KnowledgeService>();
builder.Services.AddSingleton<PlaywrightRunnerService>();
builder.Services.AddSingleton<EmailService>();
builder.Services.AddSingleton<TicketWorkflowService>();

// Workers
builder.Services.AddSingleton<TicketJobQueue>();
builder.Services.AddHostedService<QdrantStartupService>();
builder.Services.AddHostedService<SupportTriageWorker>();
builder.Services.AddHostedService<EmailPollingWorker>();

var app = builder.Build();

var webRoot = app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot");
Directory.CreateDirectory(Path.Combine(webRoot, "screenshots"));
Directory.CreateDirectory(Path.Combine(app.Environment.ContentRootPath, "auth"));

app.UseCors();
app.UseRateLimiter();
app.UseStaticFiles();
app.UseSwagger();
app.UseSwaggerUI();
app.MapControllers();
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

app.Logger.LogInformation("TARS API on {Api} · Swagger {Api}/swagger · UI {Ui}", appOptions.Api, appOptions.Api, appOptions.Frontend);
app.Run();
