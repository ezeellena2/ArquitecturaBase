using Hangfire.PostgreSql;
using Hangfire.PostgreSql.Factories;
using Hangfire.Storage;

namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>
/// Incluso después de detectar una fila visible, otra sesión podría tomarla o borrarla. El proveedor reintenta
/// al vencer QueuePollInterval. Cancelamos únicamente la toma antes de ese plazo, nunca la ejecución del job.
/// </summary>
internal sealed class PassiveJobStorage(NpgsqlConnectionFactory factory, PostgreSqlStorageOptions options)
    : PostgreSqlStorage(factory, options)
{
    public override IStorageConnection GetConnection()
    {
        // Conserva el EnsureInitialized del proveedor, incluso si tuvo que diferir el alta de su esquema.
        using var initialized = base.GetConnection();
        return new BoundedConnection(this);
    }

    private sealed class BoundedConnection(PostgreSqlStorage storage) : PostgreSqlConnection(storage)
    {
        public override IFetchedJob FetchNextJob(string[] queues, CancellationToken cancellationToken)
        {
            using var taking = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            taking.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                return base.FetchNextJob(queues, taking.Token);
            }
            catch (OperationCanceledException) when (taking.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new JobNoLongerAvailableException();
            }
        }
    }

    internal sealed class JobNoLongerAvailableException : Exception;
}
