using System.Text.Json;
using ArquitecturaBase.Application.Models.StructuredData;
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
        Assert.Equal(["Urgente", "Qué pasó", "Cuándo pasó", "Costo estimado", "Lugar", "Fotos"], view.Values.Select(value => value.Label));
        Assert.Equal(false, view.Values[0].Value);
        Assert.Equal("Se rompió la persiana", view.Values[1].Value);
        Assert.Null(view.Values[2].Value);
        Assert.Null(view.Values[3].Value);
        Assert.Equal("Depósito", Assert.IsType<StructuredRecordChoiceValue>(view.Values[4].Value).Label);
        Assert.Null(view.Values[5].Value);
        var english = await View(fixture, new Dictionary<string, string> { ["place"] = place.Options[0].ChoiceId.ToString("D") }, culture: "en");
        Assert.Equal("Warehouse", Assert.IsType<StructuredRecordChoiceValue>(english!.Values[4].Value).Label);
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

        Assert.Equal(["3", "2.5", "7.5"], view!.Values.Select(value => (string)value.Value!));
        Assert.Equal((2, 2), (view.RequiredFilled, view.RequiredTotal));
    }

    [Fact]
    public async Task The_option_of_a_catalog_is_named_even_after_it_was_turned_off()
    {
        using var fixture = new FormEntryFixture();
        var item = fixture.AddItem("Depósito", 1);
        Assert.True(fixture.Catalogs.Catalog.SetManualItemActive(item, false).IsSuccess);

        var view = await View(fixture, new Dictionary<string, string> { [$"field_{fixture.FieldId:N}"] = item.Id.ToString("D") });

        Assert.Equal("Depósito", Assert.IsType<StructuredRecordChoiceValue>(view!.Values.Single().Value).Label);
    }

    [Fact]
    public async Task Without_the_version_there_is_no_view()
    {
        using var fixture = new FormEntryFixture();

        Assert.Null(await fixture.View.ViewAsync(new(fixture.Catalogs.DefinitionId, Guid.NewGuid(), fixture.Actor, "es",
            new Dictionary<string, string>(), new Dictionary<Guid, int>()), Ct));
    }
}
