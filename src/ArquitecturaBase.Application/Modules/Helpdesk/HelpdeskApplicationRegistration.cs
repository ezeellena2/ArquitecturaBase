using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.Modules.Helpdesk;

/// <summary>
/// Lo de Application del módulo Soporte (ADR 0036): los permisos, la capacidad del front y la validación de la conexión.
/// Las opciones las enlaza AddHelpdeskInfrastructure con la configuración del host.
/// </summary>
public static class HelpdeskApplicationRegistration
{
    public static IServiceCollection AddHelpdeskApplication(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPermissionCatalogSource, HelpdeskPermissionCatalogSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IClientCapabilitySource, HelpdeskClientCapabilitySource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<HelpdeskOptions>, HelpdeskOptionsValidator>());
        services.AddOptions<HelpdeskOptions>().ValidateOnStart();
        return services;
    }
}
