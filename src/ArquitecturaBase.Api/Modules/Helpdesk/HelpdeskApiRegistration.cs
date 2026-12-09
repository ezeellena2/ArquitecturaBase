using Microsoft.AspNetCore.Authentication;
using System.Threading.RateLimiting;
using ArquitecturaBase.Api.Modules.Helpdesk.Routing;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.Modules.Helpdesk;

/// <summary>
/// Lo de Api del módulo Soporte (ADR 0036): la convención que saca sus rutas con la conexión apagada, como las de WhatsApp,
/// y los topes por persona del alta y de la subida de video, como los de ARCA. Program.cs lo llama en el bloque del módulo;
/// el núcleo no nombra nada de acá.
/// </summary>
public static class HelpdeskApiRegistration
{
    public const string CreatePolicy = "helpdesk-create";
    public const string VideoUploadPolicy = "helpdesk-video-upload";

    public static IServiceCollection AddHelpdeskApi(this IServiceCollection services)
    {
        services.AddSingleton<HelpdeskPlaybackCookieProtector>();
        services.AddSingleton<IHelpdeskPlaybackToken>(provider => provider.GetRequiredService<HelpdeskPlaybackCookieProtector>());
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, HelpdeskPlaybackAuthenticationHandler>(
                HelpdeskPlaybackAuthenticationHandler.CookieScheme, _ => { })
            .AddPolicyScheme(HelpdeskPlaybackAuthenticationHandler.SelectionScheme, null, options =>
                options.ForwardDefaultSelector = context =>
                {
                    if (!context.Request.Headers.ContainsKey("Authorization")
                        && context.Request.Cookies.ContainsKey(HelpdeskPlaybackCookieProtector.CookieName))
                    {
                        return HelpdeskPlaybackAuthenticationHandler.CookieScheme;
                    }

                    var authentication = context.RequestServices.GetRequiredService<IOptions<AuthenticationOptions>>().Value;
                    return authentication.DefaultAuthenticateScheme ?? authentication.DefaultScheme;
                });
        services.AddOptions<MvcOptions>()
            .Configure<IOptions<HelpdeskOptions>>((options, helpdesk) =>
                options.Conventions.Add(new ConditionalHelpdeskRouteConvention(helpdesk.Value.IsEnabled)));
        services.AddOptions<HelpdeskRateLimitOptions>().BindConfiguration(HelpdeskOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.Configure<RateLimiterOptions>(options =>
        {
            options.AddPolicy(CreatePolicy, PerActorCreate);
            options.AddPolicy(VideoUploadPolicy, PerActorVideoUpload);
        });
        return services;
    }

    // Una ventana de una hora por persona; sin sesión no se llega (el permiso responde 401 antes), pero la IP queda de respaldo.
    private static RateLimitPartition<string> PerActorCreate(HttpContext context)
    {
        var options = context.RequestServices.GetRequiredService<IOptions<HelpdeskRateLimitOptions>>().Value;
        return Partition(context, "create:", options.RequestsPerHour);
    }

    private static RateLimitPartition<string> PerActorVideoUpload(HttpContext context)
    {
        var options = context.RequestServices.GetRequiredService<IOptions<HelpdeskRateLimitOptions>>().Value;
        return Partition(context, "video:", options.VideoUploadsPerHour);
    }

    private static RateLimitPartition<string> Partition(HttpContext context, string prefix, int permitLimit)
    {
        var actorId = context.RequestServices.GetRequiredService<ICurrentUser>().UserId;
        var actorKey = actorId?.ToString() ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous";
        return RateLimitPartition.GetFixedWindowLimiter(prefix + actorKey,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permitLimit, Window = TimeSpan.FromHours(1), QueueLimit = 0 });
    }
}
