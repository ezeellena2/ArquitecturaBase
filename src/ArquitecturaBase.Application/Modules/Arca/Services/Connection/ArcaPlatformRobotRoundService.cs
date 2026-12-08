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
        DateTime nowUtc;
        DateTime? nextDue;
        try
        {
            await processor.ProcessDuePlatformAsync(cancellationToken);
            nowUtc = timeProvider.GetUtcNow().UtcDateTime;
            nextDue = await reader.FindNextDuePlatformAtAsync(nowUtc, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new InvalidOperationException($"ARCA platform robot round failed ({exception.GetType().Name}).");
        }

        if (nextDue is not { } dueUtc)
        {
            return null;
        }

        var delay = dueUtc - nowUtc;
        return delay > TimeSpan.Zero ? delay : FallbackRetryDelay;
    }
}
