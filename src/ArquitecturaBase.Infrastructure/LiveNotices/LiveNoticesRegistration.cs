using ArquitecturaBase.Application.Interfaces.Integrations.Notifications;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Infrastructure.LiveNotices;

internal static class LiveNoticesRegistration
{
    public static IServiceCollection AddLiveNotices(this IServiceCollection services)
    {
        services.AddOptions<LiveNoticesOptions>()
            .BindConfiguration(LiveNoticesOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<LiveNoticeHub>();
        services.AddSingleton<ILiveNoticeHub>(serviceProvider => serviceProvider.GetRequiredService<LiveNoticeHub>());

        services.AddScoped<LiveNoticeOutbox>();
        services.AddScoped<ILiveNoticeOutbox>(serviceProvider => serviceProvider.GetRequiredService<LiveNoticeOutbox>());

        return services;
    }
}
