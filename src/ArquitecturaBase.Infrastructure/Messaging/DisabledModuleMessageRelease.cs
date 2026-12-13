using Microsoft.Extensions.Logging;
using Npgsql;
using Wolverine.Persistence.Durability.ScheduledMessageManagement;

namespace ArquitecturaBase.Infrastructure.Messaging;

/// <summary>
/// ADR 0040 (AB-345): al arrancar, vuelve a programar como vencidos los avisos que <see cref="DisabledModuleMessageDeferral"/>
/// estacionó y cuyo módulo está prendido, con los mensajes programados de Wolverine y sin SQL propio sobre sus tablas. Los de un
/// módulo que sigue apagado quedan estacionados. Sigue hasta que lo soltado se procesa: si mientras conviven dos revisiones la
/// vieja, con el módulo apagado, lo vuelve a estacionar, lo suelta otra vez. Una falla pasajera se reintenta hasta completar y,
/// mientras tanto, <see cref="IsIncomplete"/> deja <c>/health</c> en Degraded; una permanente queda en un Error.
/// </summary>
internal sealed partial class DisabledModuleMessageRelease(
    Func<IScheduledMessages> store,
    Func<string> serviceName,
    Func<string?, bool> belongsToDisabledModule,
    TimeProvider clock,
    ILogger<DisabledModuleMessageRelease> logger)
{
    private const int PageSize = 100;

    // Lo que tarda en volver una base que pestañea y en procesarse lo soltado; después, cada 5 min.
    private static readonly TimeSpan[] ShortDelays =
    [
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(1),
    ];

    private static readonly TimeSpan LongDelay = TimeSpan.FromMinutes(5);

    /// <summary>Ya vencida para cualquier reloj: la próxima revisión de Wolverine lo toma.</summary>
    internal static readonly DateTimeOffset Due = DateTimeOffset.UnixEpoch;

    private volatile bool _incomplete;

    /// <summary>Si el último intento de soltar los estacionados falló: hasta que uno complete, alguno puede seguir estacionado.</summary>
    public bool IsIncomplete => _incomplete;

    public async Task ReleaseAtStartupAsync(CancellationToken cancellationToken)
    {
        var released = new HashSet<Guid>();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var scheduled = store();
                released.UnionWith(await ReleaseParkedAsync(scheduled, cancellationToken));
                released = await StillScheduledAsync(scheduled, released, cancellationToken);
                _incomplete = false;
                if (released.Count == 0)
                {
                    return;
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                _incomplete = true;
                var exceptionType = exception.GetType().Name;
                if (!IsTransient(exception))
                {
                    LogReleaseIncomplete(logger, attempt, exceptionType);
                    return;
                }

                LogReleaseRetry(logger, attempt, exceptionType);
            }

            await Task.Delay(attempt <= ShortDelays.Length ? ShortDelays[attempt - 1] : LongDelay, clock, cancellationToken);
        }
    }

    // Por tipo de mensaje de un módulo prendido. Todos los estacionados tienen la misma hora, así que cualquier orden entre ellos es
    // arbitrario: cada lectura toma otra vez la primera página, que ya no tiene lo recién soltado. La cuenta del tipo acota las lecturas.
    private async Task<List<Guid>> ReleaseParkedAsync(IScheduledMessages scheduled, CancellationToken cancellationToken)
    {
        var released = new List<Guid>();
        var counts = await scheduled.SummarizeAsync(serviceName(), cancellationToken);
        foreach (var type in counts.GroupBy(count => count.MessageType, StringComparer.Ordinal).Where(group => !belongsToDisabledModule(group.Key)))
        {
            for (var read = 0; read <= type.Sum(count => count.Count) / PageSize; read++)
            {
                var page = await scheduled.QueryAsync(new ScheduledMessageQuery
                {
                    MessageType = type.Key,
                    ExecutionTimeFrom = DisabledModuleMessageDeferral.ParkedUntil,
                    PageSize = PageSize,
                }, cancellationToken);
                if (page.Messages.Count == 0)
                {
                    break;
                }

                foreach (var message in page.Messages)
                {
                    await scheduled.RescheduleAsync(message.Id, Due, cancellationToken);
                    released.Add(message.Id);
                }
            }
        }

        if (released.Count > 0)
        {
            LogReleased(logger, released.Count);
        }

        return released;
    }

    // Lo soltado que todavía no se procesó: vencido sin tomar, o estacionado otra vez por una revisión con el módulo apagado.
    private static async Task<HashSet<Guid>> StillScheduledAsync(IScheduledMessages scheduled, HashSet<Guid> released,
        CancellationToken cancellationToken)
    {
        if (released.Count == 0)
        {
            return released;
        }

        var still = await scheduled.QueryAsync(new ScheduledMessageQuery { MessageIds = [.. released], PageSize = released.Count },
            cancellationToken);
        return [.. still.Messages.Select(message => message.Id)];
    }

    private static bool IsTransient(Exception exception) =>
        exception is TimeoutException or NpgsqlException { IsTransient: true };

    [LoggerMessage(Level = LogLevel.Information, Message = "Released {Count} parked messages of modules enabled again.")]
    private static partial void LogReleased(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Releasing the parked messages of enabled modules failed on attempt {Attempt} with {ExceptionType}; it is retried.")]
    private static partial void LogReleaseRetry(ILogger logger, int attempt, string exceptionType);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "The parked messages of enabled modules remain parked after {Attempt} attempt(s) ({ExceptionType}). Restart the host once the cause is resolved.")]
    private static partial void LogReleaseIncomplete(ILogger logger, int attempt, string exceptionType);
}
