using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Connection;

namespace ArquitecturaBase.Application.Modules.Arca.Services.Connection;

/// <summary>
/// Una ronda del robot de ARCA del lado de la plataforma (ADR 0039, MW5): procesa las corridas listas y programa la espera hasta el
/// próximo reintento o lease activo.
/// </summary>
internal sealed class ArcaPlatformRobotRoundService(
    IArcaPlatformRobotProcessor processor,
    IArcaRobotRunReader reader,
    TimeProvider timeProvider) : IArcaPlatformRobotRoundService
{
    private static readonly TimeSpan FallbackRetryDelay = TimeSpan.FromSeconds(30);

    public async Task<TimeSpan?> RunAsync(CancellationToken cancellationToken)
    {
        await processor.ProcessDuePlatformAsync(cancellationToken);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        if (await reader.FindNextDuePlatformAtAsync(nowUtc, cancellationToken) is not { } dueUtc)
        {
            return null;
        }

        var delay = dueUtc - nowUtc;
        return delay > TimeSpan.Zero ? delay : FallbackRetryDelay;
    }
}
