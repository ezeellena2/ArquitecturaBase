using ArquitecturaBase.Domain.Common;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ArquitecturaBase.Infrastructure.Persistence.WorkNotices;

/// <summary>
/// La conexión que escucha los avisos de trabajo de esta copia de la app (ADR 0038). Es una conexión propia, fuera del pool
/// y directa a PostgreSQL, porque un PgBouncer en modo transacción no admite <c>LISTEN</c>. Despierta a los workers de cada
/// aviso y, cada vez que empieza a escuchar, también al reconectar, a todos: los avisos no quedan guardados y mientras no
/// escuchaba se pudo perder alguno. Su latido de 60 s, por debajo de los 4 minutos en que Azure corta una conexión quieta,
/// sólo la mantiene viva: no busca trabajo. Si se corta, vuelve a conectarse en el acto y, si sigue fallando, con la escala
/// común.
/// </summary>
internal sealed partial class WorkNoticeListener(
    IConfiguration configuration,
    WorkWakeUps wakeUps,
    TimeProvider timeProvider,
    ILogger<WorkNoticeListener> logger) : BackgroundService
{
    internal const string ApplicationName = "arquitecturabase-work-notices";

    private const string ListenSql = $"LISTEN {WorkNotice.Channel}";

    private const int KeepAliveSeconds = 60;

    // Después de la primera falla se reconecta en el acto; si sigue fallando, espera de 1 s, duplicando, hasta 30 s.
    private static readonly RetrySchedule Reconnection = new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var connectionString = new NpgsqlConnectionStringBuilder(PersistenceRegistration.GetConnectionString(configuration))
        {
            ApplicationName = ApplicationName,
            Pooling = false,
            KeepAlive = KeepAliveSeconds,
        }.ConnectionString;

        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ListenAsync(connectionString, () => failures = 0, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                failures++;
                var delay = failures == 1 ? TimeSpan.Zero : Reconnection.DelayAfter(failures - 1);
                LogListeningFailed(logger, exception.GetType().Name, delay.TotalSeconds);

                try
                {
                    if (delay > TimeSpan.Zero)
                    {
                        await Task.Delay(delay, timeProvider, stoppingToken);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }

    private async Task ListenAsync(string connectionString, Action listening, CancellationToken stoppingToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        connection.Notification += (_, notice) => wakeUps.Wake(notice.Payload);
        await connection.OpenAsync(stoppingToken);

        await using (var listen = new NpgsqlCommand(ListenSql, connection))
        {
            await listen.ExecuteNonQueryAsync(stoppingToken);
        }

        listening();
        LogListening(logger);
        wakeUps.WakeAll();

        while (true)
        {
            await connection.WaitAsync(stoppingToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Listening for work notices")]
    private static partial void LogListening(ILogger logger);

    // Sólo el tipo: el mensaje de una excepción de la base puede traer datos de la conexión.
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Listening for work notices failed with {ExceptionType}; it listens again in {DelaySeconds} s")]
    private static partial void LogListeningFailed(ILogger logger, string exceptionType, double delaySeconds);
}
