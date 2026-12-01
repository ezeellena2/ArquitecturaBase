using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

/// <summary>
/// "helpdesk" en la readiness (<c>/health</c>), como <c>EmailHealthCheck</c>: Degraded mientras haya un pedido «No se pudo
/// enviar», y nunca Unhealthy, porque un Jira caído no debe sacar la Api de servicio. Lo lee de la base, así todos los hosts
/// dicen lo mismo; el caché de la readiness (<c>CachedHealthCheckService</c>) evita una consulta por pedido. Va sin el tag
/// "live": un reinicio no arregla la conexión con Jira. Se registra sólo con el módulo prendido.
/// </summary>
internal sealed class HelpdeskHealthCheck(IHelpdeskRequestReader reader) : IHealthCheck
{
    public const string Name = "helpdesk";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await reader.ExistsFailedAsync(cancellationToken)
            ? HealthCheckResult.Degraded(
                "A support request could not be sent to Jira after its attempts. It is still retried: check the Helpdesk:Jira "
                + "connection (the site, the project, the issue types and the token of the support account).")
            : HealthCheckResult.Healthy();
}
