using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>
/// A report of the core or of a module, also a private one (ADR 0055): its owner registers it with <c>TryAddEnumerable</c> and the
/// core gives it its screen, its Excel and its PDF, with the same limits and permissions. It only reads. The usual way to write one is
/// <see cref="ArquitecturaBase.Application.Channels.Reports.ReportSource{TRow}"/>, which only needs its sheet and its rows, or
/// <see cref="ArquitecturaBase.Application.Channels.Reports.TabbedReportSource{TData}"/>, with a tab for each question it answers.
/// </summary>
public interface IReportSource
{
    /// <summary>Its name in the address: lower case, digits and hyphens («stock-by-branch»). No other report has it.</summary>
    string Key { get; }

    string ViewPermission { get; }

    /// <summary>Apart from seeing it: whoever exports can send it outside.</summary>
    string ExportPermission { get; }

    ReportDescription Describe(string culture);

    Task<Result<ReportReading>> ReadAsync(ReportQuery query, CancellationToken cancellationToken);
}
