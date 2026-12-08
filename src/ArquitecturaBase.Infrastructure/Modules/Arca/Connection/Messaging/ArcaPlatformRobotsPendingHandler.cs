using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using Wolverine;

namespace ArquitecturaBase.Infrastructure.Modules.Arca.Connection.Messaging;

/// <summary>
/// Adaptador de Wolverine para <see cref="ArcaPlatformRobotsPending"/> (ADR 0039, MW5): corre el lado de la plataforma del robot de ARCA
/// y reprograma si queda una corrida esperando o con reserva activa.
/// </summary>
public sealed class ArcaPlatformRobotsPendingHandler(IArcaPlatformRobotRoundService service)
{
    public async Task<object?> HandleAsync(ArcaPlatformRobotsPending message, CancellationToken cancellationToken) =>
        await service.RunAsync(cancellationToken) switch
        {
            null => null,
            { } delay when delay <= TimeSpan.Zero => message,
            { } delay => message.DelayedFor(delay),
        };
}
