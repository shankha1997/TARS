using Microsoft.Extensions.DependencyInjection;
using Tars.Application.Interfaces.Services;
using Tars.Application.Services;

namespace Tars.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton<IUsageTrackingService, UsageTrackingService>();
        services.AddSingleton<IAnalyticsService, AnalyticsService>();
        services.AddSingleton<IProjectSearchMetaCache, ProjectSearchMetaCache>();
        services.AddSingleton<IRagDocumentService, RagDocumentService>();
        services.AddSingleton<IChatRagService, ChatRagService>();
        services.AddSingleton<INarrationService, NarrationService>();
        return services;
    }
}
