using System.Text.Json;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Channels;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

// AB-338, CC8-A: what a person who follows a load reads of it.
public sealed class FormConversationViewTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CanonicalFormField Question(string key, string type, bool required, string es) =>
        new(Guid.NewGuid(), key, type, new Dictionary<string, string> { ["es"] = es, ["en"] = es + " (en)" }, null, required,
            type is "shortText" or "longText" ? 300 : null, null);

    private static FormEntryFixture Fixture(params CanonicalFormField[] questions)
    {
        var fixture = new FormEntryFixture();
        fixture.SchemaJson = JsonSerializer.Serialize(new FormVersionSchema(1, questions), JsonSerializerOptions.Web);
        return fixture;
    }

    private static Task<StructuredConversationView?> View(FormEntryFixture fixture, Dictionary<string, string> answers,
        Dictionary<Guid, int>? files = null, string culture = "es") =>
        fixture.View.ViewAsync(new(fixture.Catalogs.DefinitionId, fixture.Catalogs.Version.Id, fixture.Actor, culture, answers,
            files ?? []), Ct);

    [Fact]
    public async Task Every_visible_question_is_read_with_its_value_or_empty_and_the_required_ones_are_counted()
    {
        var yes = Question("urgent", "boolean", false, "Urgente");
        var what = Question("what", "longText", true, "Qué pasó");
        var when = Question("when", "date", true, "Cuándo pasó");
        var cost = Question("cost", "decimal", false, "Costo estimado");
        var place = Question("place", "choice", true, "Lugar") with
        {
            Options = [new(Guid.NewGuid(), new Dictionary<string, string> { ["es"] = "Depósito", ["en"] = "Warehouse" })],
        };
        var photos = Question("photos", "photo", true, "Fotos") with { Files = new(1, 3) };
        var hidden = Question("why", "shortText", true, "Por qué") with { ShowWhen = new(yes.FieldId, ["true"]) };
        using var fixture = Fixture(yes, what, when, cost, place, photos, hidden);

        var view = await View(fixture, new Dictionary<string, string>
        {
            ["urgent"] = "false", ["what"] = "Se rompió la persiana", ["place"] = place.Options![0].ChoiceId.ToString("D"),
        }, new Dictionary<Guid, int> { [photos.FieldId] = 2 });

        Assert.NotNull(view);
        // What, when, place and photos; the hidden question is not asked.
        Assert.Equal((3, 4), (view.RequiredFilled, view.RequiredTotal));
        Assert.Equal(["Urgente", "Qué pasó", "Cuándo pasó", "Costo estimado", "Lugar", "Fotos"], view.Questions.Select(value => value.Label));
        Assert.Equal(false, view.Questions[0].Value);
        Assert.Equal("Se rompió la persiana", view.Questions[1].Value);
        Assert.Null(view.Questions[2].Value);
        Assert.Null(view.Questions[3].Value);
        Assert.Equal("Depósito", Assert.IsType<StructuredRecordChoiceValue>(view.Questions[4].Value).Label);
        Assert.Null(view.Questions[5].Value);
        var english = await View(fixture, new Dictionary<string, string> { ["place"] = place.Options[0].ChoiceId.ToString("D") }, culture: "en");
        Assert.Equal("Warehouse", Assert.IsType<StructuredRecordChoiceValue>(english!.Questions[4].Value).Label);
    }

    [Fact]
    public async Task A_calculation_is_read_as_the_server_makes_it()
    {
        var quantity = Question("quantity", "decimal", true, "Cantidad");
        var price = Question("price", "decimal", true, "Precio");
        var total = Question("total", "decimal", false, "Total") with
        {
            Calculation = new(FormCalculation.Multiply, [quantity.FieldId, price.FieldId]),
        };
        using var fixture = Fixture(quantity, price, total);

        var view = await View(fixture, new Dictionary<string, string> { ["quantity"] = "3", ["price"] = "2.5" });

        Assert.Equal(["3", "2.5", "7.5"], view!.Questions.Select(value => (string)value.Value!));
        Assert.Equal((2, 2), (view.RequiredFilled, view.RequiredTotal));
    }

    [Fact]
    public async Task The_option_of_a_catalog_is_named_even_after_it_was_turned_off()
    {
        using var fixture = new FormEntryFixture();
        var item = fixture.AddItem("Depósito", 1);
        Assert.True(fixture.Catalogs.Catalog.SetManualItemActive(item, false).IsSuccess);

        var view = await View(fixture, new Dictionary<string, string> { [$"field_{fixture.FieldId:N}"] = item.Id.ToString("D") });

        Assert.Equal("Depósito", Assert.IsType<StructuredRecordChoiceValue>(view!.Questions.Single().Value).Label);
    }

    [Fact]
    public async Task The_questions_come_in_their_sections_and_the_option_they_start_with_is_marked()
    {
        using var fixture = new FormEntryFixture();
        var item = fixture.AddItem("Depósito", 1);
        var what = Question("what", "shortText", false, "Qué pasó");
        var place = Question("place", "choice", false, "Lugar") with { Source = new(fixture.Catalogs.Catalog.Id, Default: item.Id) };
        fixture.SchemaJson = JsonSerializer.Serialize(new FormVersionSchema(1, [what, place],
            [new(1, new Dictionary<string, string> { ["es"] = "Dónde", ["en"] = "Where" })]), JsonSerializerOptions.Web);

        var view = await View(fixture, new Dictionary<string, string> { ["place"] = item.Id.ToString("D") });

        Assert.Equal([(null, false), ("Dónde", true)], view!.Questions.Select(question => (question.Section, question.IsDefault)));
    }

    // The strip is read with every thread: it counts without reading a catalog, and the dialog reads every catalog at once.
    [Fact]
    public async Task A_strip_counts_without_reading_catalogs_and_the_values_read_them_at_once()
    {
        using var fixture = new FormEntryFixture();
        var item = fixture.AddItem("Depósito", 1);
        var answers = new Dictionary<string, string> { [$"field_{fixture.FieldId:N}"] = item.Id.ToString("D") };

        var strip = await fixture.View.ViewAsync(new(fixture.Catalogs.DefinitionId, fixture.Catalogs.Version.Id, fixture.Actor, "es",
            answers, new Dictionary<Guid, int>(), WithValues: false), Ct);

        Assert.Equal((1, 1, 0), (strip!.RequiredFilled, strip.RequiredTotal, strip.Questions.Count));
        Assert.Equal(0, fixture.SavedOptionReads);
        await View(fixture, answers);
        Assert.Equal(1, fixture.SavedOptionReads);
    }

    // The saved responses of loads: the number as it is read everywhere and the state each has now, only of receipts that saved.
    [Fact]
    public async Task The_saved_responses_say_their_number_and_their_state()
    {
        using var fixture = new FormEntryFixture();
        var (receipt, recordId, definitionId, versionId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var names = "{\"es\":\"Reporte\",\"en\":\"Report\"}";
        var records = new FakeFormRecordReadBatch
        {
            Batch = new([new(receipt, recordId, 42, definitionId, "REP", versionId, 2, names, "{}", "[]")],
                new Dictionary<Guid, FormResponseVersionRow> { [versionId] = new(versionId, 2, names, "{}", "es", ["es", "en"]) }),
        };
        fixture.RecordStates[recordId] = "PendingApproval";
        var source = new BusinessFormConversationSource(fixture.View, records, fixture);

        var saved = Assert.Single(await source.ListSavedAsync([receipt, receipt], "en", Ct));

        Assert.Equal((receipt, recordId, "REP-000042", 2L, "Report", "PendingApproval"),
            (saved.SourceReceiptId, saved.RecordId, saved.Number, saved.VersionNumber, saved.Name, saved.State));
        Assert.Empty(await source.ListSavedAsync([], "es", Ct));
        Assert.Equal(1, records.Reads);
    }

    [Fact]
    public async Task Without_the_version_there_is_no_view()
    {
        using var fixture = new FormEntryFixture();

        Assert.Null(await fixture.View.ViewAsync(new(fixture.Catalogs.DefinitionId, Guid.NewGuid(), fixture.Actor, "es",
            new Dictionary<string, string>(), new Dictionary<Guid, int>()), Ct));
    }
}
