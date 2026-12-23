using System.Globalization;
using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Models.Documents;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;
internal static class FormExportPolicy
{
    /// <summary>
    /// A date with numbers only, as the app writes it: two digits for the day and the month, day first in Spanish and
    /// month first in English (XL2 and the rule of dates).
    /// </summary>
    public static string DateFormat(string culture) => DisplayDates.WorkbookDay(culture);

    /// <summary>A moment, such as when a response arrived: its date and, after a comma, its hour, as the sheet of the app shows it.</summary>
    public static string DateTimeFormat(string culture) => DisplayDates.WorkbookMoment(culture);

    /// <summary>A datum of a result (RE1-A) as an Excel cell of its kind; empty without a value.</summary>
    public static WorkbookCell ResultCell(string kind, string? value) => value is null ? new("text", null) : kind switch
    {
        StructuredRecordResultField.Date => new("date", DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToDateTime(TimeOnly.MinValue)),
        StructuredRecordResultField.Number or StructuredRecordResultField.Amount => new("decimal", decimal.Parse(value, CultureInfo.InvariantCulture)),
        _ => new("text", value),
    };

    public static WorkbookCell Cell(FormResponseCell cell)
    {
        if (cell.State == "NotAsked") return new("text", "—");
        if (cell.State == "Unanswered") return new("text", null);
        return cell.Type switch
        {
            "decimal" => new("decimal", decimal.Parse((string)cell.Value!, CultureInfo.InvariantCulture)),
            "date" => new("date", DateOnly.ParseExact((string)cell.Value!, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToDateTime(TimeOnly.MinValue)),
            "boolean" => new("boolean", cell.Value),
            "choice" when cell.Value is StructuredRecordChoiceValue choice => new("text", choice.Label + (string.IsNullOrEmpty(choice.Detail) ? "" : " · " + choice.Detail)),
            "multiChoice" when cell.Value is IReadOnlyList<StructuredRecordChoiceValue> choices => new("text", string.Join("; ", choices.Select(choice => choice.Label))),
            "photo" or "document" when cell.Value is IReadOnlyList<StructuredRecordFileValue> files => new("text", files.Count.ToString(CultureInfo.InvariantCulture) + " · " + string.Join("; ", files.Select(file => file.Name))),
            _ => new("text", cell.Value),
        };
    }
    /// <summary>
    /// A part of a point (UB4-A), a number column each so Excel can filter, sort and map it: 0 latitude, 1 longitude and 2 the
    /// accuracy in meters, empty when it did not come.
    /// </summary>
    public static WorkbookCell LocationCell(FormResponseCell cell, int part)
    {
        if (cell.State != "Answered" || cell.Value is not StructuredRecordLocationValue location) return Cell(cell);
        return part switch
        {
            0 => new("decimal", location.Latitude),
            1 => new("decimal", location.Longitude),
            _ => location.AccuracyMeters is { } meters ? new("integer", (long)meters) : new("text", null),
        };
    }
    public static WorkbookCell CatalogField(FormResponseCell cell, Guid fieldId)
    {
        if (cell.State != "Answered") return Cell(cell);
        if (cell.Type == "multiChoice")
        {
            var choices = (IReadOnlyList<StructuredRecordChoiceValue>)cell.Value!;
            return new("text", choices.Count == 0 ? null : string.Join("; ", choices.Select(choice =>
            {
                var value = choice.Fields?.SingleOrDefault(field => field.FieldId == fieldId);
                return value is null ? "—" : value.Type == "catalog" ? value.Text : value.Value;
            })));
        }
        var field = ((StructuredRecordChoiceValue)cell.Value!).Fields?.SingleOrDefault(field => field.FieldId == fieldId);
        if (field is null) return new("text", "—");
        return field.Type switch
        {
            "integer" => new("integer", long.Parse(field.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)),
            "decimal" => new("decimal", decimal.Parse(field.Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture)),
            "date" => new("date", DateOnly.ParseExact(field.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToDateTime(TimeOnly.MinValue)),
            "boolean" => new("boolean", bool.Parse(field.Value)),
            "catalog" => new("text", field.Text),
            "text" => new("text", field.Value),
            _ => throw new InvalidOperationException("The captured catalog field type is invalid."),
        };
    }

    public static WorkbookCell CatalogValue(FormResponseCell cell)
    {
        if (cell.State != "Answered") return Cell(cell);
        if (cell.Type == "multiChoice")
        {
            var values = ((IReadOnlyList<StructuredRecordChoiceValue>)cell.Value!).Select(choice => choice.Value).Where(value => value is not null).ToArray();
            return new("text", values.Length == 0 ? null : string.Join("; ", values));
        }
        var choice = (StructuredRecordChoiceValue)cell.Value!;
        if (choice.Value is null) return new("text", null);
        return choice.ValueType switch
        {
            "Integer" => new("integer", long.Parse(choice.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)),
            "Decimal" => new("decimal", decimal.Parse(choice.Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture)),
            "Date" => new("date", DateOnly.ParseExact(choice.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToDateTime(TimeOnly.MinValue)),
            _ => throw new InvalidOperationException("The captured catalog value type is invalid."),
        };
    }
}
