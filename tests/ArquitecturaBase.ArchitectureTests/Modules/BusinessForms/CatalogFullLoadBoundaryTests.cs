using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.ArchitectureTests.Support;

namespace ArquitecturaBase.ArchitectureTests.Modules.BusinessForms;

public sealed class CatalogFullLoadBoundaryTests
{
    [Fact]
    public void A_catalog_can_be_materialized_only_for_explicit_full_catalog_work()
    {
        const string services = "ArquitecturaBase.Application.Modules.BusinessForms.Services.";
        var reader = typeof(IFormCatalogReader);
        var listAll = nameof(IFormCatalogReader.ListAllItemsAsync);
        var allowedPaths = new HashSet<(string Owner, string Method)>
        {
            // A spreadsheet contains the entire catalog and its source labels.
            (services + "FormCatalogExportService", "ExportAsync"),
            (services + "FormCatalogFieldPresentation", "SourcesAsync"),
            // Import compares every row and can match any code in a source.
            (services + "FormCatalogImportService", "PreviewAsync"),
            (services + "FormCatalogImportService", "ApplyAsync"),
            (services + "FormCatalogImportService", "PreviewFromAssistantAsync"),
            (services + "FormCatalogImportService", "ApplyFromAssistantAsync"),
            (services + "FormCatalogImportRecorder", "WithFieldsAsync"),
            (services + "FormCatalogImportRecorder", "RecordAsync"),
            // Bulk field conversion and filling the catalog for an issued party run under the write locks.
            (services + "FormCatalogFieldRecorder", "PrepareAsync"),
            (services + "FormIssuedCatalogItemRecorder", "AddAsync"),
            // The explicit presentation and publication checks validate the full offer.
            (services + "FormCatalogService", "CheckPresentationAsync"),
            (services + "FormPublicationGuard", "ValidateCatalogsAsync"),
            (services + "FormPublicationGuard", "InspectCatalogsAsync"),
        };

        var calls = CallSites.Calls(reader.Assembly);
        var fullLoads = calls.Where(call => call.DeclaringType == reader.FullName && call.Method == listAll);
        var allowedOwners = allowedPaths.Select(path => path.Owner).ToHashSet(StringComparer.Ordinal);
        Assert.All(fullLoads, call => Assert.Contains(call.Owner, allowedOwners));

        var fullSourceLoad = Assert.Single(calls, call => call.DeclaringType == services + "FormCatalogFieldPresentation" && call.Method == "SourcesAsync");
        Assert.Equal(services + "FormCatalogExportService", fullSourceLoad.Owner);

        var paths = CallSites.CallsOnPublicPaths(reader.Assembly, reader.FullName!, listAll);
        Assert.Contains(paths, path => path.Owner == services + "FormCatalogService" && path.Method == "CheckPresentationAsync");
        Assert.All(paths, path => Assert.Contains((path.Owner, path.Method), allowedPaths));
    }
}
