using System.Globalization;
using ArquitecturaBase.Application.Models.SystemQueries;
using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Channels;

internal static class ExternalQueryAnswer
{
    internal static (string Text, bool Complete, IReadOnlyList<SystemQueryRow> Rows) Format(ExternalQueryResult? result, string culture, bool shortMessage)
    {
        if (result is null) return Notice("QueryUnavailable", false);
        if (result.Rows.Count == 0) return Notice("QueryEmpty", true);

        static (string, bool, IReadOnlyList<SystemQueryRow>) Notice(string key, bool complete)
        {
            var text = ExternalDatabasesText.Get(key);
            return (text, complete, [new(null, [new("", text)])]);
        }

        var evidence = new List<SystemQueryRow>();
        var lines = new List<string>();
        var suffix = ExternalDatabasesText.Get("QueryPartial");
        var remaining = (shortMessage ? 900 : 3500) - suffix.Length - 1;
        var complete = !result.HasMore;
        foreach (var row in result.Rows)
        {
            var cells = row.Select((cell, i) =>
            {
                var name = result.Columns[i].Trim();
                var value = Display(cell, culture);
                return new SystemQueryValue(name, value);
            }).ToArray();
            var line = string.Join(" · ", cells.Select(v => v.Label.Length > 0 ? $"{v.Label} = {v.Value}" : v.Value));
            if (line.Length > remaining)
            {
                complete = false;
                if (lines.Count == 0)
                {
                    evidence.Add(new(null, cells));
                    lines.Add(line[..(char.IsHighSurrogate(line[remaining - 1]) ? remaining - 1 : remaining)] + "…");
                }
                break;
            }
            evidence.Add(new(null, cells));
            lines.Add(line);
            remaining -= line.Length + 1;
        }
        if (!complete) lines.Add(suffix);
        return (string.Join("\n", lines), complete, evidence);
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
