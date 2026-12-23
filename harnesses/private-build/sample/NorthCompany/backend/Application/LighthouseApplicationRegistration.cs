using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.Lighthouse.Channels;
using ArquitecturaBase.Application.Modules.Lighthouse.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Lighthouse.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Application.Modules.Lighthouse;

public static class LighthouseApplicationRegistration
{
    public static IServiceCollection AddLighthouseApplication(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPermissionCatalogSource, LighthousePermissionCatalogSource>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IReportSource, SignalReport>());
        services.TryAddScoped<ISignalService, SignalService>();
        services.TryAddScoped<ISignalReviewService, SignalReviewService>();
        return services;
    }
}
