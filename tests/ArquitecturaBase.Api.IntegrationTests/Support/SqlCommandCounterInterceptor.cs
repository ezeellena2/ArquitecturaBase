using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Support;

/// <summary>
/// EC-D10: captura por flujo asíncrono (<see cref="AsyncLocal{T}"/>) los comandos SQL y savepoints ejecutados por EF Core,
/// aislando cada ventana de medición de otros tests en paralelo y de tareas de fondo del host.
/// </summary>
public sealed class SqlCommandCounterInterceptor : DbCommandInterceptor, IDbTransactionInterceptor
{
    private static readonly AsyncLocal<SqlCaptureSession?> CurrentSession = new();

    public static SqlCommandCounterInterceptor Instance { get; } = new();

    public static SqlCaptureSession StartCapture()
    {
        var previous = CurrentSession.Value;
        SqlCaptureSession? session = null;
        session = new SqlCaptureSession(() =>
        {
            if (ReferenceEquals(CurrentSession.Value, session))
            {
                CurrentSession.Value = previous;
            }
        });
        CurrentSession.Value = session;
        return session;
    }

    public override DbDataReader ReaderExecuted(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result)
    {
        RecordCommand(command, eventData.Duration);
        return base.ReaderExecuted(command, eventData, result);
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        RecordCommand(command, eventData.Duration);
        return base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
    }

    public override int NonQueryExecuted(
        DbCommand command,
        CommandExecutedEventData eventData,
        int result)
    {
        RecordCommand(command, eventData.Duration);
        return base.NonQueryExecuted(command, eventData, result);
    }

    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        RecordCommand(command, eventData.Duration);
        return base.NonQueryExecutedAsync(command, eventData, result, cancellationToken);
    }

    public override object? ScalarExecuted(
        DbCommand command,
        CommandExecutedEventData eventData,
        object? result)
    {
        RecordCommand(command, eventData.Duration);
        return base.ScalarExecuted(command, eventData, result);
    }

    public override ValueTask<object?> ScalarExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        object? result,
        CancellationToken cancellationToken = default)
    {
        RecordCommand(command, eventData.Duration);
        return base.ScalarExecutedAsync(command, eventData, result, cancellationToken);
    }

    public void CreatedSavepoint(DbTransaction transaction, TransactionEventData eventData)
    {
        _ = transaction;
        RecordSavepoint(eventData);
    }

    public Task CreatedSavepointAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        CancellationToken cancellationToken = default)
    {
        _ = transaction;
        _ = cancellationToken;
        RecordSavepoint(eventData);
        return Task.CompletedTask;
    }

    private static void RecordCommand(DbCommand command, TimeSpan duration)
    {
        if (CurrentSession.Value is not { } session)
        {
            return;
        }

        var parameters = new List<CapturedSqlParameter>(command.Parameters.Count);
        foreach (DbParameter parameter in command.Parameters)
        {
            parameters.Add(new CapturedSqlParameter(
                parameter.ParameterName, parameter.Value, parameter.DbType, (parameter as NpgsqlParameter)?.Clone()));
        }

        session.AddCommand(new CapturedSqlCommand(command.CommandText, parameters, duration));
    }

    private static void RecordSavepoint(TransactionEventData eventData)
    {
        if (CurrentSession.Value is not { } session)
        {
            return;
        }

        session.AddSavepoint(eventData.EventIdCode);
    }
}

/// <summary>Un parámetro capturado; <paramref name="Original"/> conserva el tipo exacto de Npgsql para volver a planear la sentencia.</summary>
public sealed record CapturedSqlParameter(string ParameterName, object? Value, DbType DbType, NpgsqlParameter? Original = null);

public sealed record CapturedSqlCommand(
    string CommandText,
    IReadOnlyList<CapturedSqlParameter> Parameters,
    TimeSpan Duration);

public sealed class SqlCaptureSession(Action onDispose) : IDisposable
{
    private readonly ConcurrentQueue<CapturedSqlCommand> _commands = new();
    private readonly ConcurrentQueue<string> _savepoints = new();
    private int _disposed;

    public IReadOnlyList<CapturedSqlCommand> Commands => [.. _commands];

    public IReadOnlyList<string> Savepoints => [.. _savepoints];

    public int Count => _commands.Count;

    public void Clear()
    {
        while (_commands.TryDequeue(out _))
        {
        }

        while (_savepoints.TryDequeue(out _))
        {
        }
    }

    public void AssertMaxCommands(int max)
    {
        var snapshot = Commands;
        Assert.True(
            snapshot.Count <= max,
            $"Expected at most {max} SQL commands, but executed {snapshot.Count}:{Environment.NewLine}{FormatCommands(snapshot)}");
    }

    public void AssertDoesNotTouchTable(string tableName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
        var pattern = new Regex($@"(?:""{Regex.Escape(tableName)}""|\b{Regex.Escape(tableName)}\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var touching = Commands.Where(command => pattern.IsMatch(command.CommandText)).ToArray();

        Assert.True(
            touching.Length == 0,
            $"Expected 0 SQL commands touching table '{tableName}', but found {touching.Length}:{Environment.NewLine}{FormatCommands(touching)}");
    }

    public void AssertNoSavepoints()
    {
        var savepoints = Savepoints;
        var sqlSavepoints = Commands
            .Where(command => command.CommandText.Contains("SAVEPOINT", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assert.True(
            savepoints.Count == 0 && sqlSavepoints.Length == 0,
            $"Expected 0 SAVEPOINT operations, but captured {savepoints.Count} transaction savepoints ([{string.Join(", ", savepoints)}]) and {sqlSavepoints.Length} SQL savepoint commands.");
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            onDispose();
        }
    }

    internal void AddCommand(CapturedSqlCommand command)
    {
        if (Volatile.Read(ref _disposed) == 0)
        {
            _commands.Enqueue(command);
        }
    }

    internal void AddSavepoint(string name)
    {
        if (Volatile.Read(ref _disposed) == 0)
        {
            _savepoints.Enqueue(name);
        }
    }

    private static string FormatCommands(IReadOnlyList<CapturedSqlCommand> commands) =>
        string.Join(
            Environment.NewLine + "---" + Environment.NewLine,
            commands.Select((command, index) => $"[{index + 1}] ({command.Duration.TotalMilliseconds:F1} ms) {command.CommandText}"));
}
