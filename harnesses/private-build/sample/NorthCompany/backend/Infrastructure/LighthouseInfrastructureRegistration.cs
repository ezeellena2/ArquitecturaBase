using ArquitecturaBase.Application.Modules.Lighthouse.Interfaces.Persistence;
using ArquitecturaBase.Infrastructure.Jobs;
using ArquitecturaBase.Infrastructure.Messaging;
using ArquitecturaBase.Infrastructure.Modules.Lighthouse.Persistence.Readers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Infrastructure.Modules.Lighthouse;

public static class LighthouseInfrastructureRegistration
{
    public const string SignalQueue = "lighthouse-signals";

    public static IServiceCollection AddLighthouseInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddScoped<ISignalReader, SignalReader>();
        services.TryAddSingleton<LighthouseReviewJob>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHangfireRecurringJob, LighthouseReviewJob>(
            provider => provider.GetRequiredService<LighthouseReviewJob>()));
        services.AddNotification<SignalChanged, SignalChangedHandler>(SignalQueue, configuration.GetValue("Lighthouse:Worker:Enabled", true),
            static (handler, message, cancellationToken) => handler.HandleAsync(message, cancellationToken));
        return services;
    }
}
