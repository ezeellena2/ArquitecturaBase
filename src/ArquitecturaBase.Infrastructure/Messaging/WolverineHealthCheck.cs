using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace ArquitecturaBase.Infrastructure.Messaging;

/// <summary>
/// "wolverine" en la readiness (<c>/health</c>, ADR 0039, punto 5 y H14): <see cref="HealthStatus.Healthy"/> en lo normal, y
/// <see cref="HealthStatus.Degraded"/> si la cola de errores (<c>wolverine.wolverine_dead_letters</c>) tiene mensajes o si la
/// consulta de mensajería falla. Va sin el tag <c>live</c> para no degradar <c>/alive</c>, y guarda el resultado 60 s sobre
/// <see cref="TimeProvider"/> para que el probe de Azure (cada 10 s) no sume consultas a PostgreSQL en cada pedido.
/// </summary>
internal sealed class WolverineHealthCheck(string connectionString, TimeProvider timeProvider) : IHealthCheck
{
    public const string Name = "wolverine";

    public static readonly TimeSpan CacheWindow = TimeSpan.FromSeconds(60);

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
        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(CancellationToken.None).ConfigureAwait(false);
            await using var command = new NpgsqlCommand(
                $"SELECT EXISTS (SELECT 1 FROM {MessagingRegistration.Schema}.wolverine_dead_letters);",
                connection);
            var hasDeadLetters = await command.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false) is true;
            return hasDeadLetters
                ? HealthCheckResult.Degraded("Wolverine error queue contains dead-lettered messages.")
                : HealthCheckResult.Healthy();
        }
        catch (Exception)
        {
            return HealthCheckResult.Degraded("Wolverine messaging storage could not be checked.");
        }
        finally
        {
            lock (_gate)
            {
                _freshUntil = timeProvider.GetUtcNow() + CacheWindow;
            }
        }
    }
}
