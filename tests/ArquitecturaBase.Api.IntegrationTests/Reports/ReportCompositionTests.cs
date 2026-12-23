using System.Text.RegularExpressions;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Tests.Shared.Reports;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Reports;

/// <summary>
/// Every report of the installation, also the ones a module adds: with a key of its own, its two permissions in the catalog and a sheet
/// that names only what it has. A mistake here would show up the first time someone opens it.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed partial class ReportCompositionTests(ApiFactory factory)
{
    [Fact]
    public async Task Every_installed_report_has_its_key_its_permissions_and_a_complete_sheet() => await factory.ExecuteScopeAsync(services =>
    {
        var sources = services.GetServices<IReportSource>().ToArray();
        Assert.Empty(Mistakes(sources, services.GetRequiredService<IPermissionCatalog>().Contains));
        return Task.CompletedTask;
    });

    [Fact]
    public void The_check_accepts_the_report_of_the_tests_and_finds_what_is_wrong()
    {
        string[] catalog = [SalesReport.View, SalesReport.Export];

        Assert.Empty(Mistakes([new SalesReport()], catalog.Contains));
        Assert.Equal(["test-sales: the key is repeated", "test-sales: 'test-reports.export' is not in the permission catalog"],
            Mistakes([new SalesReport(), new SalesReport()], code => code == SalesReport.View).Distinct());
    }

    internal static IEnumerable<string> Mistakes(IReadOnlyCollection<IReportSource> sources, Func<string, bool> permission)
    {
        foreach (var source in sources)
        {
            if (!Key().IsMatch(source.Key)) yield return $"{source.Key}: a key goes in lower case, with digits and hyphens";
            if (sources.Count(other => other.Key == source.Key) > 1) yield return $"{source.Key}: the key is repeated";
            foreach (var code in new[] { source.ViewPermission, source.ExportPermission })
                if (!permission(code)) yield return $"{source.Key}: '{code}' is not in the permission catalog";
            if (source.ViewPermission == source.ExportPermission) yield return $"{source.Key}: exporting is a permission of its own";
            foreach (var culture in new[] { "es", "en" })
                foreach (var mistake in Mistakes(source.Describe(culture))) yield return $"{source.Key} ({culture}): {mistake}";
        }
    }

    private static IEnumerable<string> Mistakes(ReportDescription report)
    {
        if (report.Columns.Select(column => column.Id).Distinct().Count() != report.Columns.Count) yield return "a column is repeated";
        if (report.Columns.All(column => column.Hidden)) yield return "it has no column in sight";
        if (report.Filters.Select(filter => filter.Id).Distinct().Count() != report.Filters.Count) yield return "a filter is repeated";
        if (report.Filters.Count(filter => filter.Pinned) > 3) yield return "the bar has room for three filters in sight";
        if (report.Files.Count == 0) yield return "it offers no file";
        if (new[] { report.Title, report.One, report.Many }.Any(string.IsNullOrWhiteSpace)) yield return "it has a text missing";
    }

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex Key();
}
