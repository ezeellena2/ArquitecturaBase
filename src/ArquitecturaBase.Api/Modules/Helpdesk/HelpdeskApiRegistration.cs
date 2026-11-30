using ArquitecturaBase.Api.Modules.Helpdesk.Routing;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.Modules.Helpdesk;

/// <summary>
/// Lo de Api del módulo Soporte (ADR 0036): la convención que saca sus rutas con la conexión apagada, como las de WhatsApp.
/// Program.cs lo llama en el bloque del módulo; el núcleo no nombra nada de acá.
/// </summary>
public static class HelpdeskApiRegistration
{
    public static IServiceCollection AddHelpdeskApi(this IServiceCollection services)
    {
        services.AddOptions<MvcOptions>()
            .Configure<IOptions<HelpdeskOptions>>((options, helpdesk) =>
                options.Conventions.Add(new ConditionalHelpdeskRouteConvention(helpdesk.Value.IsEnabled)));
        return services;
    }
}
