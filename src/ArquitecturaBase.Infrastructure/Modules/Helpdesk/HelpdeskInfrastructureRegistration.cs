using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

/// <summary>
/// Lo de Infrastructure del módulo Soporte (ADR 0036): la conexión con Jira sale de la configuración del host
/// (<c>Helpdesk</c>), que carga el despliegue; la valida AddHelpdeskApplication al arrancar.
/// </summary>
public static class HelpdeskInfrastructureRegistration
{
    public static IServiceCollection AddHelpdeskInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<HelpdeskOptions>().Bind(configuration.GetSection(HelpdeskOptions.SectionName));
        return services;
    }
}
