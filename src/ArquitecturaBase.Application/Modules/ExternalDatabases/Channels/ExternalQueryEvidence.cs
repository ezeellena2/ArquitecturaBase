using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Models.SystemQueries;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Channels;

internal static class ExternalQueryEvidence
{
    internal const int OutputBytes = ExternalQueryState.ResultBytes;

    internal static (bool Complete, IReadOnlyList<SystemQueryRow> Rows) Read(ExternalQueryResult? result, string culture)
    {
        if (result is null) return (false, []);
        var rows = new List<SystemQueryRow>();
        // Reserve space for the envelope. Keep whole rows so a truncated cell never changes a number.
        var remaining = OutputBytes - 64;
        foreach (var row in result.Rows)
        {
            var cells = row.Select((cell, i) => new SystemQueryValue(result.Columns[i].Trim(), Display(cell, culture))).ToArray();
            remaining -= JsonSerializer.SerializeToUtf8Bytes(cells, JsonSerializerOptions.Web).Length + 1;
            if (remaining < 0) return (false, rows);
            rows.Add(new(null, cells));
        }
        return (!result.HasMore, rows);
    }

    private static string Display(object? value, string culture) => value switch
    {
        null => ExternalDatabasesText.Get("QueryNull"),
        decimal amount => DisplayNumbers.Number(amount, culture),
        int or long or short or byte => DisplayNumbers.Number(Convert.ToInt64(value, CultureInfo.InvariantCulture), culture),
        DateTime date => date.ToString(date.TimeOfDay == TimeSpan.Zero ? "d" : "g", DisplayNumbers.Culture(culture)),
        DateTimeOffset date => date.ToString("g", DisplayNumbers.Culture(culture)),
        _ => Convert.ToString(value, DisplayNumbers.Culture(culture)) ?? "",
    };
}
