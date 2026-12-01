using System.Threading.RateLimiting;
using ArquitecturaBase.Api.Modules.Helpdesk.Routing;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.Modules.Helpdesk;

/// <summary>
/// Lo de Api del módulo Soporte (ADR 0036): la convención que saca sus rutas con la conexión apagada, como las de WhatsApp,
/// y el tope por persona del alta, como los de ARCA. Program.cs lo llama en el bloque del módulo; el núcleo no nombra nada
/// de acá.
/// </summary>
public static class HelpdeskApiRegistration
{
    public const string CreatePolicy = "helpdesk-create";

    public static IServiceCollection AddHelpdeskApi(this IServiceCollection services)
    {
        services.AddOptions<MvcOptions>()
            .Configure<IOptions<HelpdeskOptions>>((options, helpdesk) =>
                options.Conventions.Add(new ConditionalHelpdeskRouteConvention(helpdesk.Value.IsEnabled)));
        services.AddOptions<HelpdeskRateLimitOptions>().BindConfiguration(HelpdeskOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.Configure<RateLimiterOptions>(options => options.AddPolicy(CreatePolicy, PerActor));
        return services;
    }

    // Una ventana de una hora por persona; sin sesión no se llega (el permiso responde 401 antes), pero la IP queda de respaldo.
    private static RateLimitPartition<string> PerActor(HttpContext context)
    {
        var options = context.RequestServices.GetRequiredService<IOptions<HelpdeskRateLimitOptions>>().Value;
        var actorId = context.RequestServices.GetRequiredService<ICurrentUser>().UserId;
        return RateLimitPartition.GetFixedWindowLimiter(actorId?.ToString() ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = options.RequestsPerHour, Window = TimeSpan.FromHours(1), QueueLimit = 0 });
    }
}
