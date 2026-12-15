using System.Text.Json;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

// AB-338, regla 6: conversing, BusinessForms builds the offer of the catalogs from the answers, as a response loaded in the app.
public sealed class FormConversationCapturePolicyTests
{
    private static StructuredRecordCaptureRequest Request(FormEntryFixture fixture, Dictionary<string, string> answers, string culture = "es") =>
        new(Guid.NewGuid(), fixture.Catalogs.DefinitionId, fixture.Catalogs.Version.Id, fixture.Actor,
            new DateTime(2026, 10, 30, 13, 58, 0, DateTimeKind.Utc), answers) { PresentationCulture = culture };

    private static string Key(FormEntryFixture fixture) => "field_" + fixture.FieldId.ToString("N");

    [Fact]
    public async Task The_chosen_option_is_offered_to_the_capture_in_the_language_of_the_person()
    {
        using var fixture = new FormEntryFixture();
        fixture.AddItem("Other", 1);
        var chosen = fixture.AddItem("Chosen", 2);
        var request = Request(fixture, new() { [Key(fixture)] = chosen.Id.ToString("D") }, "en");

        var response = await fixture.Conversation.CaptureAsync(request, CancellationToken.None);

        Assert.Equal(fixture.Captured, response with { Presentation = null });
        var (sent, unoffered) = Assert.Single(fixture.Conversations);
        Assert.Null(unoffered);
        Assert.Equal("en", sent.PresentationCulture);
        var offer = Assert.Single(sent.Catalogs!);
        Assert.Equal((fixture.FieldId, chosen.Id), (offer.FieldId, Assert.Single(offer.Options).Id));
        Assert.Equal(request.SourceReceiptId, sent.SourceReceiptId);
    }

    // AB-338, E4 (B3): what the channel says of a saved response, as the app says it: its number with the form's prefix, the path of the
    // app that shows it, and whether a rule asked for its approval.
    [Theory]
    [InlineData("Received", false, false)]
    [InlineData("Received", true, true)]
    [InlineData("PendingApproval", false, true)]
    public async Task A_saved_response_says_its_number_where_the_app_shows_it_and_whether_it_waits_for_approval(string state, bool requested, bool awaiting)
    {
        using var fixture = new FormEntryFixture();
        fixture.Outcome = fixture.Outcome with { State = state, ApprovalRequested = requested };

        var response = await fixture.Conversation.CaptureAsync(Request(fixture, []), CancellationToken.None);

        Assert.Equal(new StructuredRecordPresentation("VIS-000042",
            $"/formularios/{fixture.Catalogs.DefinitionId:D}/respuestas/{fixture.Captured.RecordId:D}", awaiting), response.Presentation);
    }

    [Fact]
    public async Task A_refused_capture_says_nothing_of_a_saved_response()
    {
        using var fixture = new FormEntryFixture();
        fixture.Captured = new("Rejected", null, null, "Forms.Record.InvalidResponse");

        Assert.Null((await fixture.Conversation.CaptureAsync(Request(fixture, []), CancellationToken.None)).Presentation);
    }

    [Fact]
    public async Task Every_option_of_a_multiple_choice_is_offered()
    {
        using var fixture = new FormEntryFixture(questionType: "multiChoice");
        var first = fixture.AddItem("First", 1);
        var second = fixture.AddItem("Second", 2);

        await fixture.Conversation.CaptureAsync(Request(fixture,
            new() { [Key(fixture)] = JsonSerializer.Serialize(new[] { first.Id.ToString("D"), second.Id.ToString("D") }) }), CancellationToken.None);

        Assert.Equal([first.Id, second.Id], Assert.Single(Assert.Single(fixture.Conversations).Request.Catalogs!).Options.Select(option => option.Id));
    }

    [Fact]
    public async Task The_options_of_the_items_of_a_block_are_offered_together()
    {
        using var fixture = new FormEntryFixture();
        var first = fixture.AddItem("First", 1);
        var second = fixture.AddItem("Second", 2);
        var texts = new Dictionary<string, string> { ["es"] = "Items" };
        var group = new CanonicalFormField(Guid.NewGuid(), "items", "group", texts, null, false, null, null, null, Rows: new(0, 10));
        var inner = new CanonicalFormField(fixture.FieldId, Key(fixture), "choice", texts, null, true, null, null, new(fixture.Catalogs.Catalog.Id),
            Repeated: true);
        fixture.SchemaJson = JsonSerializer.Serialize(new FormVersionSchema(1, [group, inner]), JsonSerializerOptions.Web);
        var rows = new[] { first, second }.Select(item => new Dictionary<string, string> { [inner.Key] = item.Id.ToString("D") });

        await fixture.Conversation.CaptureAsync(Request(fixture, new() { ["items"] = JsonSerializer.Serialize(rows) }), CancellationToken.None);

        Assert.Equal([first.Id, second.Id], Assert.Single(Assert.Single(fixture.Conversations).Request.Catalogs!).Options.Select(option => option.Id));
    }

    [Fact]
    public async Task An_option_that_is_no_longer_active_goes_to_the_capture_on_its_question()
    {
        using var fixture = new FormEntryFixture();
        var item = fixture.AddItem("Removed", 1);
        fixture.Catalogs.Items.Remove(item);

        await fixture.Conversation.CaptureAsync(Request(fixture, new() { [Key(fixture)] = item.Id.ToString("D") }), CancellationToken.None);

        var (sent, unoffered) = Assert.Single(fixture.Conversations);
        Assert.Equal(FormRecordErrors.CatalogItemInactive.Code, unoffered!.Code);
        Assert.Null(sent.Catalogs);
    }

    // A value that is no option, and items that are no items, are the capture's to reject: nothing is offered for them.
    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("[1, 2]")]
    public async Task A_value_that_is_no_option_reaches_the_capture_as_it_is(string value)
    {
        using var fixture = new FormEntryFixture();

        await fixture.Conversation.CaptureAsync(Request(fixture, new() { [Key(fixture)] = value }), CancellationToken.None);

        var (sent, unoffered) = Assert.Single(fixture.Conversations);
        Assert.Null(unoffered);
        Assert.Null(sent.Catalogs);
        Assert.Equal(value, sent.Answers[Key(fixture)]);
    }

    // A retry returns what was saved without rebuilding the offer, which the catalog may no longer allow.
    [Fact]
    public async Task A_saved_receipt_is_answered_without_building_the_offer()
    {
        using var fixture = new FormEntryFixture { Existing = new("Completed", Guid.NewGuid(), 7, null) };

        var response = await fixture.Conversation.CaptureAsync(
            Request(fixture, new() { [Key(fixture)] = Guid.NewGuid().ToString("D") }), CancellationToken.None);

        // What it saved, presented as the first time (B3).
        Assert.Equal(fixture.Existing, response with { Presentation = null });
        Assert.NotNull(response.Presentation);
        Assert.Empty(fixture.Conversations);
        Assert.Empty(fixture.ItemQueries);
    }
}
