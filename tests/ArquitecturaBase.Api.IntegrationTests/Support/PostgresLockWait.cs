using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Support;

internal static class PostgresLockWait
{
    public static async Task<int?> FindBlockedBackendAsync(NpgsqlTransaction transaction, int blockerPid, Task request,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        await using var waiters = new NpgsqlCommand("""
            SELECT pid FROM pg_locks
            WHERE NOT granted AND @blocker = ANY (pg_blocking_pids(pid))
            LIMIT 1
            """, transaction.Connection, transaction);
        waiters.Parameters.AddWithValue("blocker", blockerPid);
        while (!request.IsCompleted)
        {
            if (await waiters.ExecuteScalarAsync(timeout.Token) is int pid) return pid;
            await Task.Delay(10, timeout.Token);
        }
        return null;
    }
}
