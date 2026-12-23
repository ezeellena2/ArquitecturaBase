using System.Globalization;

namespace ArquitecturaBase.Application.Common.Formatting;

/// <summary>
/// The one way to write a date for people: numbers only, day first in Spanish and month first in English, never the month as a
/// word. A moment adds its time after a comma, 24 hours in Spanish and AM or PM in English. The screens of the front and the Excel
/// write them the same way (<c>formatDateInZone</c> and <c>formatDateTimeInZone</c>).
/// </summary>
public static class DisplayDates
{
    public static string Day(DateOnly value, string culture) => value.ToString(IsEnglish(culture) ? "MM/dd/yyyy" : "dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>A moment already in the zone of whoever reads it.</summary>
    public static string Moment(DateTime value, string culture) =>
        Day(DateOnly.FromDateTime(value), culture) + value.ToString(IsEnglish(culture) ? ", h:mm tt" : ", H:mm", CultureInfo.InvariantCulture);

    /// <summary>A whole month: «12/2026».</summary>
    public static string Month(DateOnly value) => value.ToString("MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>The same day with the hyphens a file name accepts: «23-12-2026».</summary>
    public static string FileDay(DateOnly value, string culture) => Day(value, culture).Replace('/', '-');

    /// <summary>The Excel format of a date, which writes it as <see cref="Day"/>.</summary>
    public static string WorkbookDay(string culture) => IsEnglish(culture) ? "mm/dd/yyyy" : "dd/mm/yyyy";

    /// <summary>The Excel format of a moment, which writes it as <see cref="Moment"/>.</summary>
    public static string WorkbookMoment(string culture) => IsEnglish(culture) ? "mm/dd/yyyy\", \"h:mm AM/PM" : "dd/mm/yyyy\", \"h:mm";

    private static bool IsEnglish(string culture) => culture.StartsWith("en", StringComparison.OrdinalIgnoreCase);
}
