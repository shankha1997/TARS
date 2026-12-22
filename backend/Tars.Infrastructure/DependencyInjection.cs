using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Infrastructure.DocumentProcessing.Brd;
using Tars.Infrastructure.External.ElevenLabs;
using Tars.Infrastructure.External.Gemini;
using Tars.Infrastructure.External.Supabase;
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
        var supabaseOptions = cfg.GetSection(SupabaseOptions.Section).Get<SupabaseOptions>() ?? new SupabaseOptions();

        services.AddHttpClient(GeminiClientService.HttpClientName, c => c.Timeout = Timeout.InfiniteTimeSpan);
        var elevenLabsOptions = cfg.GetSection(ElevenLabsOptions.Section).Get<ElevenLabsOptions>() ?? new ElevenLabsOptions();
        services.AddHttpClient(ElevenLabsClient.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(Math.Max(10, elevenLabsOptions.TimeoutSeconds)));
        services.AddSingleton<IElevenLabsClient, ElevenLabsClient>();
        services.AddHttpClient(SupabaseStorageService.HttpClientName, c =>
        {
            c.Timeout = TimeSpan.FromSeconds(Math.Max(5, supabaseOptions.TimeoutSeconds));
        });

        // Preserve SetApplicationName("SupportAgent") so existing DPAPI keys in ./keys stay valid across restarts.
        var dataProtection = services.AddDataProtection()
            .SetApplicationName("SupportAgent")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(env.ContentRootPath, "keys")));
        if (OperatingSystem.IsWindows()) dataProtection.ProtectKeysWithDpapi();

        // Supabase Storage & pgvector
        services.AddSingleton<ISupabaseStorageService, SupabaseStorageService>();
        services.AddSingleton<IVectorStoreService, PgVectorService>();
        services.AddSingleton<IVectorSyncService, PgVectorSyncService>();

        // Repositories (Supabase PostgreSQL via Npgsql + Dapper)
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<SupabaseConnectionStore>(sp, Path.Combine(env.ContentRootPath, "keys", "supabase.connection")));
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
        services.AddSingleton<IVoiceSettingsService, VoiceSettingsService>();
        services.AddSingleton<ISupabaseSettingsService, SupabaseSettingsService>();

        // External Clients & Document Processing
        services.AddSingleton<IGeminiClientService, GeminiClientService>();
        services.AddSingleton<IBrdDocumentReader, BrdDocumentReader>();

        // Workers
        services.AddHostedService<PgVectorStartupService>();

        return services;
    }
}
