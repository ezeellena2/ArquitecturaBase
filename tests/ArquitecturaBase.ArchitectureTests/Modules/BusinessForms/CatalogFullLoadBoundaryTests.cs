using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.ArchitectureTests.Support;

namespace ArquitecturaBase.ArchitectureTests.Modules.BusinessForms;

public sealed class CatalogFullLoadBoundaryTests
{
    private const string Services = "ArquitecturaBase.Application.Modules.BusinessForms.Services.";

    [Fact]
    public void A_catalog_can_be_materialized_only_for_explicit_full_catalog_work()
    {
        var reader = typeof(IFormCatalogReader);
        var listAll = nameof(IFormCatalogReader.ListAllItemsAsync);
        var allowedPaths = new HashSet<(string Owner, string Method)>
        {
            // A spreadsheet contains the entire catalog and its source labels.
            (Services + "FormCatalogExportService", "ExportAsync"),
            (Services + "FormCatalogFieldPresentation", "SourcesAsync"),
            // Import compares every row and can match any code in a source.
            (Services + "FormCatalogImportService", "PreviewAsync"),
            (Services + "FormCatalogImportService", "ApplyAsync"),
            (Services + "FormCatalogImportService", "PreviewFromAssistantAsync"),
            (Services + "FormCatalogImportService", "ApplyFromAssistantAsync"),
            (Services + "FormCatalogImportRecorder", "WithFieldsAsync"),
            (Services + "FormCatalogImportRecorder", "RecordAsync"),
            // A field conversion resolves any code or text of its sources, and filling the catalog for an issued party runs under the
            // write locks. Preparing the fields of any other save reads only the source options its values name (EC-7).
            (Services + "FormCatalogFieldRecorder", "WithConversionSourcesAsync"),
            (Services + "FormIssuedCatalogItemRecorder", "AddAsync"),
        };

        var calls = CallSites.Calls(reader.Assembly);
        var fullLoads = calls.Where(call => call.DeclaringType == reader.FullName && call.Method == listAll);
        var allowedOwners = allowedPaths.Select(path => path.Owner).ToHashSet(StringComparer.Ordinal);
        Assert.All(fullLoads, call => Assert.Contains(call.Owner, allowedOwners));

        var fullSourceLoad = Assert.Single(calls, call => call.DeclaringType == Services + "FormCatalogFieldPresentation" && call.Method == "SourcesAsync");
        Assert.Equal(Services + "FormCatalogExportService", fullSourceLoad.Owner);

        var paths = CallSites.CallsOnPublicPaths(reader.Assembly, reader.FullName!, listAll);
        Assert.Contains(paths, path => path.Owner == Services + "FormCatalogExportService" && path.Method == "ExportAsync");
        Assert.All(paths, path => Assert.Contains((path.Owner, path.Method), allowedPaths));
    }

    // AB-429: FindAsync counts every option and use of the catalog. A check of a question or a source reads FindSourceAsync.
    [Fact]
    public void Only_what_shows_or_changes_a_catalog_counts_its_options_and_uses()
    {
        var reader = typeof(IFormCatalogReader);
        var allowedOwners = new HashSet<string>(StringComparer.Ordinal)
        {
            Services + "FormCatalogService",
            Services + "FormCatalogExportService",
            Services + "FormCatalogImportService",
            Services + "FormCatalogProposalService",
            // It looks its provider up by the catalog key, on a click.
            Services + "FormCatalogLookupService",
        };

        var owners = CallSites.Calls(reader.Assembly)
            .Where(call => call.DeclaringType == reader.FullName && call.Method == nameof(IFormCatalogReader.FindAsync))
            .Select(call => call.Owner).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(allowedOwners.Order(StringComparer.Ordinal), owners.Order(StringComparer.Ordinal));
    }

    // EC-7: the repository loads every option, tracked, only for work over the whole catalog.
    [Fact]
    public void Every_option_of_a_catalog_is_tracked_only_for_work_over_the_whole_catalog()
    {
        var repository = typeof(IFormCatalogRepository);
        var allowedOwners = new HashSet<string>(StringComparer.Ordinal)
        {
            // A module feed adds, updates and deactivates by code.
            Services + "FormCatalogFeedService",
            // An import compares every row; the issued party is compared with every option by code and tax id.
            Services + "FormCatalogImportRecorder",
            Services + "FormIssuedCatalogItemRecorder",
            // A repeated creation compares the catalog it made with the request; ordering, deleting or a field change that reviews
            // the stored values needs them all. Any other save reads only the options it changes.
            Services + "FormCatalogService",
        };

        var owners = CallSites.Calls(repository.Assembly)
            .Where(call => call.DeclaringType == repository.FullName && call.Method == nameof(IFormCatalogRepository.ListItemsAsync))
            .Select(call => call.Owner).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(allowedOwners.Order(StringComparer.Ordinal), owners.Order(StringComparer.Ordinal));
    }

    // EC-7: whatever helpers sit in between, only these use cases can reach a load of every option. A page, the detail, a picker or
    // a check that reached one through a new helper fails here; so does an exception that no longer applies.
    [Fact]
    public void Only_work_over_the_whole_catalog_reaches_a_full_load_through_any_helper()
    {
        var reader = typeof(IFormCatalogReader);
        var repository = typeof(IFormCatalogRepository);
        var allowed = new Dictionary<(string Owner, string Method), string>
        {
            [(Services + "FormCatalogExportService", "ExportAsync")] = "a spreadsheet holds every option and its source labels",
            [(Services + "FormCatalogImportService", "PreviewAsync")] = "an import compares every row",
            [(Services + "FormCatalogImportService", "ApplyAsync")] = "an import compares every row",
            [(Services + "FormCatalogImportService", "PreviewFromAssistantAsync")] = "an import compares every row",
            [(Services + "FormCatalogImportService", "ApplyFromAssistantAsync")] = "an import compares every row",
            [(Services + "FormCatalogService", "CreateManualAsync")] = "a repeated creation compares the catalog it made with the request",
            [(Services + "FormCatalogService", "UpdateManualAsync")] = "ordering, deleting or a field change that reviews every stored value",
            [(Services + "FormCatalogFeedService", "ApplyAsync")] = "a module feed adds, updates and deactivates options by code",
            [(Services + "FormActionDispatchService", "CompleteAsync")] = "the issued party is compared with every option by code and tax id",
        };

        var calls = CallSites.ProjectCallsOnPublicPaths(reader.Assembly);
        var reached = new HashSet<(string Owner, string Method)>
        {
            (reader.FullName!, nameof(IFormCatalogReader.ListAllItemsAsync)),
            (repository.FullName!, nameof(IFormCatalogRepository.ListItemsAsync)),
        };
        bool grew;
        do
        {
            grew = false;
            foreach (var call in calls)
                if (reached.Contains((call.DeclaringType, call.Called)) && reached.Add((call.Owner, call.Method))) grew = true;
        }
        while (grew);

        var useCases = reached.Where(path => IsUseCase(reader.Assembly, path.Owner, path.Method))
            .Select(path => $"{path.Owner}.{path.Method}").Order(StringComparer.Ordinal).ToArray();
        var expected = allowed.Keys.Select(path => $"{path.Owner}.{path.Method}").Order(StringComparer.Ordinal).ToArray();

        Assert.True(expected.SequenceEqual(useCases, StringComparer.Ordinal),
            $"The use cases that reach a full load are:{Environment.NewLine}{string.Join(Environment.NewLine, useCases)}");
    }

    // A use case is a method of a contract other layers call: a service of Interfaces/Services or a port of Interfaces/Channels.
    private static bool IsUseCase(System.Reflection.Assembly assembly, string owner, string method) =>
        assembly.GetType(owner)?.GetInterfaces().Any(contract =>
            contract.Namespace is { } space && (space.EndsWith(".Interfaces.Services", StringComparison.Ordinal)
                || space.EndsWith(".Interfaces.Channels", StringComparison.Ordinal))
            && contract.GetMethods().Any(candidate => candidate.Name == method)) == true;
}
