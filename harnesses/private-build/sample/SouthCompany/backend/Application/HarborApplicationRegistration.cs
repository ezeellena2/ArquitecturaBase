using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.Harbor.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Application.Modules.Harbor;

/// <summary>The smallest private module: its permissions and a report. The template gives the routes, the screen and the files.</summary>
public static class HarborApplicationRegistration
{
    public static IServiceCollection AddHarborApplication(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPermissionCatalogSource, HarborPermissionCatalogSource>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IReportSource, DockReport>());
        return services;
    }
}
