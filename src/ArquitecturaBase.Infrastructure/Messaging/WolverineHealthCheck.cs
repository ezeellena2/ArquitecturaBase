using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ArquitecturaBase.Infrastructure.Messaging;

/// <summary>
/// "wolverine" en la readiness (<c>/health</c>, ADR 0039, punto 5 y H14): <see cref="HealthStatus.Healthy"/> en lo normal, y
/// <see cref="HealthStatus.Degraded"/> si la cola de errores (<c>wolverine.wolverine_dead_letters</c>) tiene mensajes o si la
/// consulta de mensajería falla. Va sin el tag <c>live</c> para no degradar <c>/alive</c>, guarda 60 s los resultados de consulta
/// sobre <see cref="TimeProvider"/> para que el probe de Azure (cada 10 s) no sume consultas a PostgreSQL en cada pedido, y acota
/// las fallas de almacenamiento a un plazo propio de 5 s con cacheo negativo corto y log sanitizado.
/// </summary>
internal sealed partial class WolverineHealthCheck(
    string connectionString,
    TimeProvider timeProvider,
    ILogger<WolverineHealthCheck> logger) : IHealthCheck
{
    public const string Name = "wolverine";

    public static readonly TimeSpan CacheWindow = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan FailureCacheWindow = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(5);

    private readonly Lock _gate = new();
    private Task<HealthCheckResult>? _current;
    private DateTimeOffset _freshUntil;
    private int _queries;

    internal int Queries => Volatile.Read(ref _queries);

    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        Task<HealthCheckResult> current;
        lock (_gate)
        {
            if (_current is null || (_current.IsCompleted && timeProvider.GetUtcNow() >= _freshUntil))
            {
                _current = EvaluateAsync();
            }

            current = _current;
        }

        return current.WaitAsync(cancellationToken);
    }

    private async Task<HealthCheckResult> EvaluateAsync()
    {
        Interlocked.Increment(ref _queries);
        var succeeded = false;
        try
        {
            using var timeout = new CancellationTokenSource(QueryTimeout);
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(timeout.Token).ConfigureAwait(false);
            await using var command = new NpgsqlCommand(
                $"SELECT EXISTS (SELECT 1 FROM {MessagingRegistration.Schema}.wolverine_dead_letters);",
                connection);
            var hasDeadLetters = await command.ExecuteScalarAsync(timeout.Token).ConfigureAwait(false) is true;
            succeeded = true;
            return hasDeadLetters
                ? HealthCheckResult.Degraded("Wolverine error queue contains dead-lettered messages.")
                : HealthCheckResult.Healthy();
        }
        catch (Exception exception)
        {
            LogCheckFailed(logger, exception.GetType().Name);
            return HealthCheckResult.Degraded("Wolverine messaging storage could not be checked.");
        }
        finally
        {
            lock (_gate)
            {
                _freshUntil = timeProvider.GetUtcNow() + (succeeded ? CacheWindow : FailureCacheWindow);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Wolverine messaging storage health check failed ({ExceptionType}).")]
    private static partial void LogCheckFailed(ILogger logger, string exceptionType);
}
