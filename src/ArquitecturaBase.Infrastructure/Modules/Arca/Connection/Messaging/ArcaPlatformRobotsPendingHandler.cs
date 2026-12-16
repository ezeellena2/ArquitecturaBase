using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;

namespace ArquitecturaBase.Infrastructure.Modules.Arca.Connection.Messaging;

/// <summary>
/// Adaptador de RabbitMQ para <see cref="ArcaPlatformRobotsPending"/> (ADR 0050, MW5): corre el lado de la plataforma del robot de ARCA
/// y reprograma si queda una corrida esperando o con reserva activa.
/// </summary>
public sealed class ArcaPlatformRobotsPendingHandler(IArcaPlatformRobotRoundService service)
{
    public Task<TimeSpan?> HandleAsync(ArcaPlatformRobotsPending message, CancellationToken cancellationToken) =>
        service.RunAsync(cancellationToken);
}
