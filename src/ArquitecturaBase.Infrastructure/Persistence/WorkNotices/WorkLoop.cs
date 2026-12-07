using ArquitecturaBase.Domain.Common;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Persistence.WorkNotices;

/// <summary>
/// Lo que declara un worker (ADR 0038): los trabajos que lo despiertan y las tablas de trabajo que procesa. WorkListenerTests
/// cruza las dos listas con los avisos que declara el modelo.
/// </summary>
internal interface IWorkListener
{
    static abstract IReadOnlyCollection<string> Works { get; }

    static abstract IReadOnlyCollection<Type> Tables { get; }
}

/// <summary>
/// El bucle común de un worker (ADR 0038). Al arrancar revisa una vez. Hace todo lo vencido sin pausa: <see cref="RunDueAsync"/>
/// devuelve true mientras hizo algo. Después lee la hora de lo próximo que vence (<see cref="NextDueAtUtcAsync"/>) y duerme
/// hasta esa hora o hasta un aviso de sus trabajos. Sin nada programado, sólo un aviso lo despierta: no pregunta por las dudas.
/// Un aviso que llega mientras trabaja lo hace dar otra vuelta. Una falla se registra y espera la escala común entera
/// (<see cref="AfterFailure"/>): un aviso no la corta, queda para la vuelta siguiente. Nunca apaga el host.
/// </summary>
internal abstract class WorkLoop<TWorker>(WorkWakeUps wakeUps, TimeProvider timeProvider, ILogger logger) : BackgroundService
    where TWorker : WorkLoop<TWorker>, IWorkListener
{
    /// <summary>La espera después de fallas seguidas: de 1 s, duplicando, hasta 1 min.</summary>
    internal static readonly RetrySchedule AfterFailure = new(TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(1));

    /// <summary>Hace trabajo vencido. Devuelve true si hizo algo: el bucle vuelve enseguida.</summary>
    protected abstract Task<bool> RunDueAsync(CancellationToken cancellationToken);

    /// <summary>
    /// La hora de lo próximo que este worker puede tomar, o null si no hay nada programado. Deja afuera lo que tiene tomado
    /// otro (<c>SKIP LOCKED</c>) o lo que no se puede hacer todavía, como una secuencia bloqueada: si devolviera una hora
    /// vencida que no puede tomar, el bucle no giraría en el acto, pero esperaría la escala y lo registraría.
    /// </summary>
    protected abstract Task<DateTime?> NextDueAtUtcAsync(CancellationToken cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var wakeUp = wakeUps.Listen(TWorker.Works);
        var failures = 0;
        var stalls = 0;

        while (!stoppingToken.IsCancellationRequested)
        {
            DateTime? nextDueAtUtc = null;
            TimeSpan? backoff = null;
            try
            {
                var worked = false;
                while (await RunDueAsync(stoppingToken))
                {
                    worked = true;
                }

                nextDueAtUtc = await NextDueAtUtcAsync(stoppingToken);
                failures = 0;

                // Lo vencido que no pudo tomar: la primera vez es una carrera y vuelve enseguida; la segunda, la consulta de
                // la hora no deja afuera lo tomado, y girar sin pausa sería preguntar sin parar.
                stalls = !worked && nextDueAtUtc <= timeProvider.GetUtcNow().UtcDateTime ? stalls + 1 : 0;
                if (stalls > 1)
                {
                    backoff = AfterFailure.DelayAfter(stalls - 1);
                    WorkLoopLog.DueWorkNotTaken(logger, typeof(TWorker).Name, backoff.Value.TotalSeconds);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                failures++;
                backoff = AfterFailure.DelayAfter(failures);
                WorkLoopLog.RunFailed(logger, typeof(TWorker).Name, exception.GetType().Name, backoff.Value.TotalSeconds);
            }

            try
            {
                if (backoff is { } delay)
                {
                    // La escala entera: un aviso no la corta y queda pendiente para la vuelta siguiente.
                    await Task.Delay(delay, timeProvider, stoppingToken);
                }
                else
                {
                    await wakeUp.WaitUntilAsync(nextDueAtUtc, timeProvider, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }
}

/// <summary>Los registros del bucle común, fuera del tipo genérico.</summary>
internal static partial class WorkLoopLog
{
    // Sólo el tipo: el mensaje de una excepción de la base puede traer un valor de la fila.
    [LoggerMessage(Level = LogLevel.Error,
        Message = "{Worker} failed with {ExceptionType}; it tries again in {DelaySeconds} s")]
    internal static partial void RunFailed(ILogger logger, string worker, string exceptionType, double delaySeconds);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "{Worker} has due work it cannot take; its next due time should leave out what another one took. It looks again in {DelaySeconds} s")]
    internal static partial void DueWorkNotTaken(ILogger logger, string worker, double delaySeconds);
}
