using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Infrastructure.DocumentProcessing.Brd;
using Tars.Infrastructure.External.Gemini;
using Tars.Infrastructure.External.Qdrant;
using Tars.Infrastructure.Persistence;
using Tars.Infrastructure.Security;

namespace Tars.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration cfg,
        IHostEnvironment env)
    {
        var qdrantOptions = cfg.GetSection(QdrantOptions.Section).Get<QdrantOptions>() ?? new QdrantOptions();
        var (_, qdrantEndpoint, _, _, qdrantTimeout) = qdrantOptions.Resolve(cfg["Qdrant:Url"], cfg["Qdrant:ApiKey"]);

        services.AddHttpClient(GeminiClientService.HttpClientName, c => c.Timeout = Timeout.InfiniteTimeSpan);
        services.AddHttpClient(QdrantVectorService.HttpClientName, c =>
        {
            if (Uri.TryCreate(qdrantEndpoint, UriKind.Absolute, out var qUri))
                c.BaseAddress = new Uri(qUri.AbsoluteUri.TrimEnd('/') + "/");
            c.Timeout = TimeSpan.FromSeconds(Math.Max(2, qdrantTimeout));
        });

        // Preserve SetApplicationName("SupportAgent") so existing DPAPI keys in ./keys stay valid across restarts.
        var dataProtection = services.AddDataProtection()
            .SetApplicationName("SupportAgent")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(env.ContentRootPath, "keys")));
        if (OperatingSystem.IsWindows()) dataProtection.ProtectKeysWithDpapi();

        // Repositories (Stored Procedures only)
        services.AddSingleton<IDbConnectionFactory, DbConnectionFactory>();
        services.AddSingleton<IAiSettingsRepository, AiSettingsRepository>();
        services.AddSingleton<IProjectRepository, ProjectRepository>();
        services.AddSingleton<IModuleRepository, ModuleRepository>();
        services.AddSingleton<IDocumentFileRepository, DocumentFileRepository>();
        services.AddSingleton<IDocumentImageRepository, DocumentImageRepository>();
        services.AddSingleton<IBrdUploadRepository, BrdUploadRepository>();
        services.AddSingleton<IChatHistoryRepository, ChatHistoryRepository>();
        services.AddSingleton<IUsageRepository, UsageRepository>();
        services.AddSingleton<IAnalyticsRepository, AnalyticsRepository>();
        services.AddSingleton<IDashboardRepository, DashboardRepository>();

        // Security & Token Services
        services.AddSingleton<IDocumentLinkService>(sp => new DocumentLinkService(sp.GetRequiredService<IOptions<AppOptions>>()));
        services.AddSingleton<IProjectKeyService, ProjectKeyService>();
        services.AddSingleton<IAiSettingsService, AiSettingsService>();
        services.AddSingleton<IQdrantSettingsService, QdrantSettingsService>();

        // External Clients & Document Processing
        services.AddSingleton<IGeminiClientService, GeminiClientService>();
        services.AddSingleton<IBrdDocumentReader, BrdDocumentReader>();
        services.AddSingleton<IQdrantVectorService, QdrantVectorService>();
        services.AddSingleton<IQdrantSyncService, QdrantSyncService>();

        // Workers
        services.AddHostedService<QdrantStartupService>();

        return services;
    }
}
