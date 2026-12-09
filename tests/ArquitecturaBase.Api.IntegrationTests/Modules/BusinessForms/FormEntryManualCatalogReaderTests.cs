using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

[Collection(ApiTestGroup.Name)]
public sealed class FormEntryManualCatalogReaderTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task One_query_reads_bounded_probes_the_eligible_default_and_the_groups_of_saved_options()
    {
        var connection = factory.NewDatabaseConnectionString("form_manual_probe");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        await using var app = factory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:appdb", connection));

        var names = new Dictionary<string, string> { ["es"] = "Catálogo de prueba" };
        var items = BusinessFormCatalog.CreateManual("es", names, names);
        var labels = BusinessFormCatalog.CreateManual("es", names, names);
        var filter = Guid.CreateVersion7();
        var group = Guid.CreateVersion7();
        var label = Add(labels, "group-label", 0, false);
        var earlier = Add(items, "earlier", 1);
        var tied = Add(items, "tied", 1);
        var fallback = Add(items, "eligible-default", 2);
        var wrongFilter = Add(items, "wrong-filter", 0);
        var saved = Add(items, "saved", 0, false);
        var empty = Add(items, "empty", 0, false);
        var text = Add(items, "text", 0, false);
        var missingLabel = wrongFilter.Id;
        var unmatchedLabel = Add(items, "wrong-source", 0, false);

        SetFields(items, earlier, new() { [filter] = true });
        SetFields(items, tied, new() { [filter] = true });
        SetFields(items, fallback, new() { [filter] = true, [group] = label.Id });
        SetFields(items, wrongFilter, new() { [filter] = false });
        SetFields(items, saved, new() { [filter] = true, [group] = label.Id });
        SetFields(items, empty, new() { [group] = "" });
        SetFields(items, text, new() { [group] = "Centro" });
        SetFields(items, unmatchedLabel, new() { [group] = missingLabel });

        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        db.AddRange(items, labels, label, earlier, tied, fallback, wrongFilter, saved, empty, text, unmatchedLabel);
        await db.SaveChangesAsync(Ct);

        var containment = JsonSerializer.Serialize(new Dictionary<Guid, bool> { [filter] = true });
        var single = JsonSerializer.Serialize(new Dictionary<Guid, bool> { [filter] = false });
        var none = JsonSerializer.Serialize(new Dictionary<Guid, bool> { [Guid.CreateVersion7()] = true });
        FormEntryManualOptionProbe Probe(string? match, Guid? option, int minimum = 0) =>
            new(Guid.CreateVersion7(), items.Id, match, minimum, option, [new(group, labels.Id)]);
        var eligible = Probe(containment, fallback.Id);
        var filtered = Probe(containment, wrongFilter.Id);
        var belowMinimum = Probe(containment, fallback.Id, minimum: 4);
        var inactive = Probe(containment, saved.Id);
        var one = Probe(single, fallback.Id);
        var zero = Probe(none, fallback.Id);
        var groupedQuestion = Guid.CreateVersion7();
        var textQuestion = Guid.CreateVersion7();
        var reader = services.GetRequiredService<IFormEntryManualCatalogReader>();

        using var sql = factory.CaptureSqlCommands();
        var batch = await reader.FindAsync([eligible, filtered, belowMinimum, inactive, one, zero],
            [new(groupedQuestion, items.Id, group, labels.Id, [saved.Id, saved.Id, empty.Id, earlier.Id, unmatchedLabel.Id, label.Id]),
             new(textQuestion, items.Id, group, null, [text.Id])], Ct);

        var byField = batch.Options.ToDictionary(row => row.FieldId);
        Assert.Equal((2, fallback.Id), (byField[eligible.FieldId].CappedCount, byField[eligible.FieldId].Option!.Id));
        var presentationLabel = Assert.Single(byField[eligible.FieldId].PresentationItems);
        Assert.Equal((label.Id, "group-label", false), (presentationLabel.Id, presentationLabel.TextFor("en"), presentationLabel.IsActive));
        Assert.Equal(2, byField[filtered.FieldId].CappedCount);
        Assert.Null(byField[filtered.FieldId].Option);
        Assert.Equal(3, byField[belowMinimum.FieldId].CappedCount);
        Assert.Null(byField[belowMinimum.FieldId].Option);
        Assert.Null(byField[inactive.FieldId].Option);
        Assert.Equal((1, wrongFilter.Id), (byField[one.FieldId].CappedCount, byField[one.FieldId].Option!.Id));
        Assert.Equal(0, byField[zero.FieldId].CappedCount);
        Assert.Null(byField[zero.FieldId].Option);
        Assert.Equal(5, batch.SavedGroups.Count);

        var stored = batch.SavedGroups.ToDictionary(row => row.ItemId);
        Assert.Equal(label.Id.ToString("D"), stored[saved.Id].GroupValue);
        Assert.Equal(label.Id, stored[saved.Id].GroupSourceItem!.Id);
        Assert.Equal("group-label", stored[saved.Id].GroupSourceItem!.TextFor("en"));
        Assert.False(stored[saved.Id].GroupSourceItem!.IsActive);
        Assert.Null(stored[empty.Id].GroupValue);
        Assert.Null(stored[earlier.Id].GroupValue);
        Assert.Null(stored[unmatchedLabel.Id].GroupSourceItem);
        Assert.Equal(missingLabel.ToString("D"), stored[unmatchedLabel.Id].GroupValue);
        Assert.Equal("Centro", stored[text.Id].GroupValue);
        Assert.Null(stored[text.Id].GroupSourceItem);
        Assert.DoesNotContain(label.Id, stored.Keys);

        var command = Assert.Single(sql.Commands);
        Assert.Contains("ORDER BY item.\"Position\", item.\"Id\"", command.CommandText, StringComparison.Ordinal);
        Assert.Contains("LIMIT", command.CommandText, StringComparison.Ordinal);
        Assert.DoesNotContain(items.Id.ToString("D"), command.CommandText, StringComparison.Ordinal);
    }

    private static BusinessFormCatalogItem Add(BusinessFormCatalog catalog, string code, int position, bool active = true)
    {
        var item = catalog.AddManualItem(code, code, null, null, null, position).Value;
        if (!active) Assert.True(catalog.SetManualItemActive(item, false).IsSuccess);
        return item;
    }

    private static void SetFields(BusinessFormCatalog catalog, BusinessFormCatalogItem item, Dictionary<Guid, object> fields) =>
        Assert.True(catalog.SetManualItemFields(item, JsonSerializer.Serialize(fields)).IsSuccess);
}
