using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;

public interface IExternalQuerySession
{
    Task<IReadOnlyList<string>?> SearchAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
        IReadOnlyList<string> terms, CancellationToken cancellationToken);
    Task<IReadOnlyList<string>?> DescribeAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
        IReadOnlyList<string> names, CancellationToken cancellationToken);
    /// <summary>Returns rows (possibly empty), or null on failure. Only a correctable failure sets RetryHint for this call.</summary>
    Task<ExternalQueryResult?> QueryAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
        string sql, CancellationToken cancellationToken);
}

public sealed class ExternalQueryState
{
    public const int ResultBytes = 16384;
    public string? RetryHint { get; set; }
    public Dictionary<string, int> Offsets { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Discovered { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Described { get; } = new(StringComparer.Ordinal);
}

public sealed record ExternalQueryResult(IReadOnlyList<string> Columns, IReadOnlyList<object?[]> Rows, bool HasMore)
{
    public override string ToString() => "ExternalQueryResult { [REDACTED] }";
}
