using System.Globalization;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;

internal sealed class ExternalDatabaseTargetOptions
{
    public string AllowedLocalTunnelPortRange { get; init; } = "14330-14399";
    public string[] AllowedHosts { get; init; } = [];

    public bool IsValid() => PortRange() is not null && AllowedHosts.All(ExternalDatabaseConnection.IsValidHost);

    public (int Start, int End)? PortRange()
    {
        var parts = AllowedLocalTunnelPortRange.Split('-', StringSplitOptions.TrimEntries);
        if (parts.Length == 2 &&
            int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var start) &&
            int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var end) &&
            start >= 1 && end >= start && end <= 65535)
        {
            return (start, end);
        }

        return null;
    }
}
