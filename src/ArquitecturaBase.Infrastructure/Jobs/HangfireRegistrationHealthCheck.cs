using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>
/// M2 (AB-318): «hangfire-registration» en la readiness (<c>/health</c>), donde corre el servidor de Hangfire. Desde el arranque y
/// mientras el registro de los jobs por reloj no se completó, queda Degraded: la respuesta sigue siendo 200 y Container Apps no
/// saca la copia del tráfico, pero el panel y los probes muestran que falta programar alguno. Lo lee de la memoria, sin consultar
/// la base, y va sin el tag "live": un reinicio no arregla un lock que todavía no venció.
/// </summary>
internal sealed class HangfireRegistrationHealthCheck(HangfireRecurringJobRegistrar registrar) : IHealthCheck
{
    public const string Name = "hangfire-registration";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(registrar.IsIncomplete
            ? HealthCheckResult.Degraded(
                "The recurring jobs of Hangfire are not all registered yet; the registration keeps retrying until it completes.")
            : HealthCheckResult.Healthy());
}
