using System.Collections.ObjectModel;

namespace ArquitecturaBase.Application.Models.ExternalData;

/// <summary>
/// A read that a module has in its code: one SELECT, with its values as parameters. <paramref name="Name"/> («stock.contracts») is the
/// only thing the logs say about it. With more than <paramref name="MaximumRows"/> it fails instead of returning a part.
/// </summary>
public sealed record ExternalDataQuery(string Name, string Sql, int MaximumRows)
{
    /// <summary>The value of each «@name» of the text.</summary>
    public IReadOnlyDictionary<string, object> Parameters { get; init; } = ReadOnlyDictionary<string, object>.Empty;

    public override string ToString() => $"ExternalDataQuery {{ {Name} }}";
}
