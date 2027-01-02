namespace ArquitecturaBase.Application.Models.Reports;

public enum ReportColumnType
{
    Text,

    /// <summary>A text that never splits: a number of document, a plate, a code.</summary>
    Code,
    Number,
    Date,

    /// <summary>A date with its hour, kept in UTC and shown in the zone of whoever reads it.</summary>
    Moment,

    /// <summary>A state, with the tone that says how it is going.</summary>
    State,
}

/// <summary>
/// A datum with its type: a text, a <see cref="decimal"/>, a <see cref="DateOnly"/> or a <see cref="DateTime"/> in UTC, or null
/// when the record does not have it.
/// </summary>
public readonly record struct ReportValue(object? Raw, ReportTone Tone = ReportTone.Neutral)
{
    public override string ToString() => "ReportValue { Raw = [REDACTED] }";
}

/// <summary>A column without its rows: what the screen, the PDF and the Excel need to draw it.</summary>
public record ReportColumnInfo(string Id, string Title, ReportColumnType Type)
{
    /// <summary>The decimals of a number, the same ones in the whole column.</summary>
    public int Decimals { get; init; }

    /// <summary>The ones it has where there is room for the exact number: in the opened record and in the Excel. Without them, the same ones.</summary>
    public int? ExactDecimals { get; init; }

    /// <summary>What it says when a record does not have that datum, instead of «—»: «Sin dato».</summary>
    public string? Without { get; init; }

    /// <summary>How that is going: grey unless someone has to do something about it.</summary>
    public ReportTone WithoutTone { get; init; } = ReportTone.Muted;

    /// <summary>How its two orders are said, for a state that has its own: «lo más urgente primero». Without them, by its type.</summary>
    public ReportOrderTexts? OrderTexts { get; init; }

    /// <summary>The datum people look for, in bold.</summary>
    public bool Strong { get; init; }

    /// <summary>A number the row of totals under the table adds up. The first column in sight is never one: there goes «Total (23)».</summary>
    public bool Added { get; init; }

    /// <summary>Out of the screen and of the PDF: it only goes in the Excel, with all the columns.</summary>
    public bool Hidden { get; init; }
}

/// <summary>The two orders of a column in lower case, as they go after its name: «Estado, lo más urgente primero».</summary>
public sealed record ReportOrderTexts(string Ascending, string Descending);

/// <summary>A column of the sheet of a report: what it is called and what it takes from each row.</summary>
public sealed record ReportColumn<TRow>(string Id, string Title, ReportColumnType Type, Func<TRow, ReportValue> Value) : ReportColumnInfo(Id, Title, Type)
{
    /// <summary>What orders it when it is not its own value, such as the place of a state in its circuit.</summary>
    public Func<TRow, IComparable?>? Order { get; init; }
}

/// <summary>The columns by the type of their datum, so that a sheet cannot declare a number and give a text.</summary>
public static class ReportColumn
{
    public static ReportColumn<TRow> Text<TRow>(string id, string title, Func<TRow, string?> value) =>
        new(id, title, ReportColumnType.Text, row => new(value(row)));

    public static ReportColumn<TRow> Code<TRow>(string id, string title, Func<TRow, string?> value) =>
        new(id, title, ReportColumnType.Code, row => new(value(row)));

    public static ReportColumn<TRow> Number<TRow>(string id, string title, Func<TRow, decimal?> value, int decimals = 0) =>
        new(id, title, ReportColumnType.Number, row => new(value(row))) { Decimals = decimals };

    public static ReportColumn<TRow> Date<TRow>(string id, string title, Func<TRow, DateOnly?> value) =>
        new(id, title, ReportColumnType.Date, row => new(value(row)));

    public static ReportColumn<TRow> Moment<TRow>(string id, string title, Func<TRow, DateTime?> valueUtc) =>
        new(id, title, ReportColumnType.Moment, row => new(valueUtc(row)));

    /// <summary><paramref name="order"/> is its place in the circuit; without it, it is ordered by its text.</summary>
    public static ReportColumn<TRow> State<TRow>(string id, string title, Func<TRow, string?> value, Func<TRow, ReportTone> tone, Func<TRow, int>? order = null) =>
        new(id, title, ReportColumnType.State, row => new(value(row), tone(row))) { Order = order is null ? null : row => order(row) };
}
