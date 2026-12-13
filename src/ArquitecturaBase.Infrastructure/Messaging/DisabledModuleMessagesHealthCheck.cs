using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ArquitecturaBase.Infrastructure.Messaging;

/// <summary>
/// AB-345: «disabled-module-messages» en la readiness (<c>/health</c>). Mientras no se pudieron soltar los avisos estacionados de
/// un módulo prendido, queda Degraded: la respuesta sigue siendo 200 y la liberación sigue reintentando. Lo lee de la memoria,
/// sin consultar la base, y va sin el tag "live".
/// </summary>
internal sealed class DisabledModuleMessagesHealthCheck(DisabledModuleMessageRelease release) : IHealthCheck
{
    public const string Name = "disabled-module-messages";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(release.IsIncomplete
            ? HealthCheckResult.Degraded("Parked messages of an enabled module could not be released yet; the release keeps retrying.")
            : HealthCheckResult.Healthy());
}
