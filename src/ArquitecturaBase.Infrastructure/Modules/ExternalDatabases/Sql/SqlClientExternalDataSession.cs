using System.Data;
using ArquitecturaBase.Application.Models.ExternalData;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.ExternalData;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;

/// <summary>
/// The query of a module, whole or not at all. The logs name it and say how long it took and the number of the error of SQL Server:
/// never its text, a row or the message of SqlClient, which may carry data.
/// </summary>
internal sealed partial class SqlClientExternalDataSession(SqlClientExternalDatabaseConnector connector, TimeProvider clock,
    ILogger<SqlClientExternalDataSession> logger) : IExternalDataSession
{
    // The number that SqlClient gives to its own timeout.
    private const int Timeout = -2;

    // A table that someone holds locked fails soon instead of waiting behind them, and in a deadlock this read is the one that gives way.
    private const string Limits = "SET LOCK_TIMEOUT 2500; SET DEADLOCK_PRIORITY LOW;";

    public async Task<Result<IReadOnlyList<T>>> ListAsync<T>(ExternalDatabaseTestRow connection, ExternalDataQuery query, Func<IDataRecord, T> map,
        CancellationToken cancellationToken)
    {
        if (!ExternalSqlGuard.IsOneRead(query.Sql))
        {
            throw new ArgumentException($"The external query {query.Name} has to be one SELECT that saves nothing.", nameof(query));
        }

        var started = clock.GetTimestamp();
        int Elapsed() => (int)clock.GetElapsedTime(started).TotalMilliseconds;
        try
        {
            var opened = await connector.OpenAsync(connection, cancellationToken);
            if (opened.IsFailure)
            {
                LogNotOpened(query.Name, opened.Error.Code);
                return opened.Error == ExternalDatabaseErrors.Unavailable ? ExternalDataErrors.Unavailable : ExternalDataErrors.NotReady;
            }

            await using var database = opened.Value;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(connection.Target.CommandTimeoutSeconds));
            var rows = await ReadAsync(database, query, map, connection.Target.CommandTimeoutSeconds, deadline.Token);
            if (rows is null)
            {
                LogTooManyRows(query.Name, query.MaximumRows);
                return ExternalDataErrors.TooManyRows;
            }

            var elapsed = Elapsed();
            LogRead(query.Name, rows.Count, elapsed);
            return rows;
        }
        catch (SqlException exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogFailed(query.Name, exception.Number, Elapsed());
            return ExternalDataErrors.Unavailable;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogFailed(query.Name, Timeout, Elapsed());
            return ExternalDataErrors.Unavailable;
        }
    }

    /// <summary>The rows, or null when there are more than the maximum.</summary>
    private static async Task<List<T>?> ReadAsync<T>(SqlConnection database, ExternalDataQuery query, Func<IDataRecord, T> map, int timeoutSeconds,
        CancellationToken cancellationToken)
    {
        // The transaction is never confirmed.
        await using var transaction = (SqlTransaction)await database.BeginTransactionAsync(cancellationToken);
        await using var limits = database.CreateCommand();
        limits.Transaction = transaction;
        limits.CommandText = Limits;
        await limits.ExecuteNonQueryAsync(cancellationToken);

        await using var command = database.CreateCommand();
        command.Transaction = transaction;
        command.CommandTimeout = timeoutSeconds;
        command.CommandText = query.Sql;
        foreach (var (name, value) in query.Parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        List<T> rows = [];
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (rows.Count == query.MaximumRows)
            {
                // Without this, closing the reader would bring the rest.
                command.Cancel();
                return null;
            }

            rows.Add(map(reader));
        }

        return rows;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "External query {Query} read {Rows} rows in {Elapsed} ms.")]
    private partial void LogRead(string query, int rows, int elapsed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "External query {Query} was not run: the connection failed with {Code}.")]
    private partial void LogNotOpened(string query, string code);

    [LoggerMessage(Level = LogLevel.Error, Message = "External query {Query} failed with the SQL Server error {Number} after {Elapsed} ms.")]
    private partial void LogFailed(string query, int number, int elapsed);

    [LoggerMessage(Level = LogLevel.Error, Message = "External query {Query} has more than {MaximumRows} rows and returned none.")]
    private partial void LogTooManyRows(string query, int maximumRows);
}
