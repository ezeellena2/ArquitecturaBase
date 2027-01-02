using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Settings;

namespace ArquitecturaBase.Application.Services.Reports;

/// <summary>What the PDF of a report has, already written: the chosen parts of the same reading of the screen, with the brand of the installation.</summary>
internal sealed class ReportPdfPolicy(ISystemSettingsReader settings, IPrivateFileStore files)
{
    // What a record does not have, as the lists of the app say it.
    private const string Nothing = "—";
    private const string BarRole = "chart1";

    public async Task<ReportPdf> OfAsync(ReportReading reading, IReadOnlyList<int> columns, IReadOnlyList<ReportPart> parts, ReportTextPolicy texts, string culture,
        CancellationToken cancellationToken)
    {
        var (report, tab) = (reading.Report, reading.Tab);
        return new(await BrandAsync(cancellationToken), report.Tabs.Count > 1 ? report.Title + " · " + tab.Title : tab.Title, texts.DataFrom(reading.ReadAtUtc),
            [.. reading.Filters.Select(filter => new ReportPdfFilter(filter.Title, string.Join(", ", filter.Names)))],
            parts.Contains(ReportPart.Totals) ? [.. reading.Totals.Select(total => texts.Total(total, tab)).Select(total => new ReportPdfTotal(total.Title, total.Value, total.Detail))] : [],
            parts.Contains(ReportPart.Charts) ? [.. reading.Charts.Select(chart => Chart(chart, texts.Chart(chart)))] : [],
            parts.Contains(ReportPart.Table) ? Table(reading, columns, texts) : null,
            (page, pages) => ReportTexts.Page(page, pages, culture));
    }

    // Over a standing bar there is room for the short figure; beside a lying one, for the exact one.
    private static ReportPdfChart Chart(ReportSeries series, ReportChartResponse chart) => new(chart.Title, chart.ByPeriod,
        [.. series.Bars.Zip(chart.Bars, (bar, text) => new ReportPdfBar(text.Label, bar.Size, chart.ByPeriod ? text.Brief : text.Exact, text.Share, bar.Rest > 0)
            { Marked = bar.Value > 0 ? (double)(bar.Marked / bar.Value) : 0 })]) { Legend = chart.Legend };

    private static ReportPdfTable Table(ReportReading reading, IReadOnlyList<int> columns, ReportTextPolicy texts)
    {
        var infos = columns.Select(column => reading.Tab.Columns[column]).ToArray();
        return new([.. infos.Select(info => new ReportPdfColumn(info.Title, info.Type switch
        {
            ReportColumnType.Number => ReportPdfColumnKind.Number,
            ReportColumnType.Text or ReportColumnType.State => ReportPdfColumnKind.Text,
            _ => ReportPdfColumnKind.Whole,
        }, info.Strong))], [.. reading.Records.Select(record => (IReadOnlyList<ReportPdfCell>)[.. columns.Select((column, index) =>
            texts.Cell(record.Values[column], infos[index])).Select(cell => new ReportPdfCell(cell.Text ?? Nothing, cell.Tone))])])
        {
            Note = reading.Note,
            Foot = texts.Foot(reading, columns) is { } foot ? [.. foot.Select(cell => new ReportPdfCell(cell.Text ?? ""))] : null,
        };
    }

    private async Task<ReportPdfBrand> BrandAsync(CancellationToken cancellationToken)
    {
        var presentation = await settings.FindPresentationAsync(cancellationToken);
        var appearance = presentation.Appearance;
        return new(presentation.Brand.AppName, await LogoAsync(cancellationToken), appearance.Overrides.GetValueOrDefault(BarRole) ?? appearance.PrimaryColor, appearance.HeaderColor);
    }

    private async Task<byte[]?> LogoAsync(CancellationToken cancellationToken)
    {
        if (!files.IsAvailable || await settings.FindBrandImageAsync(BrandImageKind.Logo, cancellationToken) is not { } logo) return null;
        await using var content = await files.OpenReadAsync(logo.FileKey, cancellationToken);
        if (content is null) return null;
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, cancellationToken);
        return copy.ToArray();
    }
}
