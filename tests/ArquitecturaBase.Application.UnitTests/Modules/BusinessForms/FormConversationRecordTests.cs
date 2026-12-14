using System.Text.Json;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

// AB-338, regla 6: the capture of a response loaded conversing through a channel is its own mode.
public sealed class FormConversationRecordTests
{
    private static BusinessFormCaptureFixture Fixture() => new("shortText", required: false);

    // A required text, a number, an optional CUIT and a block of one or two items with a required number.
    private static (BusinessFormCaptureFixture Fixture, IReadOnlyList<CanonicalFormField> Questions) Rows()
    {
        var label = new Dictionary<string, string> { ["es"] = "Pregunta" };
        CanonicalFormField Question(string key, string type, bool required) =>
            new(Guid.NewGuid(), key, type, label, null, required, type == "shortText" ? 80 : null, null);
        IReadOnlyList<CanonicalFormField> questions =
        [
            Question("name", "shortText", true), Question("total", "decimal", false),
            Question("tax", "shortText", false) with { Validation = FormQuestionValidation.TaxId },
            Question("items", "group", false) with { Rows = new(1, 2) },
            Question("amount", "decimal", true) with { Repeated = true },
        ];
        return (new BusinessFormCaptureFixture(questions), questions);
    }

    private static Dictionary<string, string> Valid() => new() { ["name"] = "Ana", ["items"] = "[{\"amount\":\"1\"}]" };

    private static StructuredRecordCaptureRequest Request(BusinessFormCaptureFixture fixture, string answer = "private answer") =>
        fixture.Request(new Dictionary<string, string> { [fixture.Key] = answer });

    [Fact]
    public async Task A_conversation_records_one_response_that_was_not_loaded_in_the_app()
    {
        var fixture = Fixture();
        var request = Request(fixture) with { PresentationCulture = "es" };

        var captured = await fixture.Sink.CaptureConversationAsync(request, null, CancellationToken.None);
        var replay = await fixture.Sink.CaptureConversationAsync(request, null, CancellationToken.None);

        Assert.Equal("Completed", captured.State);
        Assert.Equal(captured, replay);
        var record = Assert.Single(fixture.Repository.Records);
        Assert.False(record.EnteredInApp);
        Assert.Equal(request.SourceReceiptId, record.SourceReceiptId);
        Assert.Equal(1, fixture.Definition.LastRecordNumber);
    }

    // The offer is rebuilt by the server on every attempt, so a catalog that changed after saving does not turn the retry into another response.
    [Fact]
    public async Task The_offer_stays_out_of_the_replay()
    {
        var fixture = Fixture();
        var request = Request(fixture);
        var captured = await fixture.Sink.CaptureConversationAsync(request, null, CancellationToken.None);
        var changed = request with
        {
            Catalogs = [new(Guid.NewGuid(), "other", "Other", Guid.NewGuid(), 7, "Manual", "Catalog", [], null, "Text")],
        };

        var replay = await fixture.Sink.FindExistingConversationAsync(changed, CancellationToken.None);

        Assert.Equal(captured.Number, replay!.Number);
        Assert.Equal(captured.RecordId, replay.RecordId);
    }

    [Fact]
    public async Task A_receipt_of_a_conversation_is_not_the_receipt_of_a_channel_form()
    {
        var fixture = Fixture();
        var request = Request(fixture);
        await fixture.Sink.CaptureConversationAsync(request, null, CancellationToken.None);

        var channel = await fixture.Sink.CaptureAsync(request, CancellationToken.None);

        Assert.Equal(FormRecordErrors.ReplayConflict.Code, channel.ErrorCode);
        Assert.Single(fixture.Repository.Records);
    }

    [Fact]
    public async Task A_version_no_longer_offered_to_converse_is_rejected_and_its_replay_says_the_same()
    {
        var fixture = Fixture();
        fixture.Repository.ConversationOffered = false;
        var request = Request(fixture);

        var rejected = await fixture.Sink.CaptureConversationAsync(request, null, CancellationToken.None);
        fixture.Repository.ConversationOffered = true;
        var replay = await fixture.Sink.CaptureConversationAsync(request, null, CancellationToken.None);

        Assert.Equal("Rejected", rejected.State);
        Assert.Equal(FormRecordErrors.ConversationUnavailable.Code, rejected.ErrorCode);
        Assert.Equal(rejected.ErrorCode, replay.ErrorCode);
        Assert.Empty(fixture.Repository.Records);
        Assert.Equal(0, fixture.Definition.LastRecordNumber);
    }

    // The vigencia is read inside the boundary of the capture, under the lock of the definition; the other modes do not ask for it.
    [Fact]
    public async Task Only_a_conversation_asks_whether_the_version_is_still_offered_to_converse()
    {
        var fixture = Fixture();
        fixture.Repository.ConversationOffered = false;

        var channel = await fixture.Sink.CaptureAsync(Request(fixture), CancellationToken.None);

        Assert.Equal("Completed", channel.State);
        Assert.Empty(fixture.Repository.ConversationReads);

        var conversing = Fixture();
        conversing.Repository.OnReadConversation = () => Assert.True(conversing.UnitOfWork.InTransaction);
        await conversing.Sink.CaptureConversationAsync(Request(conversing), null, CancellationToken.None);
        Assert.Equal((conversing.Definition.Id, conversing.VersionId), Assert.Single(conversing.Repository.ConversationReads));
        Assert.Equal(conversing.Definition.Id, Assert.Single(conversing.Repository.DefinitionLocks));
    }

    [Fact]
    public async Task A_permission_revoked_before_confirming_saves_nothing()
    {
        var fixture = Fixture();
        fixture.Permission.Allowed = false;

        var rejected = await fixture.Sink.CaptureConversationAsync(Request(fixture), null, CancellationToken.None);

        Assert.Equal(FormRecordErrors.AuthorizationChanged.Code, rejected.ErrorCode);
        Assert.Empty(fixture.Repository.Records);
        Assert.Empty(fixture.Repository.Receipts);
    }

    // Regla 6: a rejection goes to its question and item, so the conversation can ask for it again.
    [Theory]
    [InlineData("missing", "name", null)]
    [InlineData("badFormat", "total", null)]
    [InlineData("badItem", "amount", 1)]
    [InlineData("tooFewItems", "items", null)]
    [InlineData("unknownKey", null, null)]
    [InlineData("versionOrder", "name", null)]
    public async Task An_incomplete_or_invalid_response_is_rejected_on_its_question_and_item(string problem, string? key, int? row)
    {
        var (fixture, questions) = Rows();
        var answers = Valid();
        if (problem is "missing" or "versionOrder") answers.Remove("name");
        if (problem is "badFormat" or "versionOrder") answers["total"] = "a lot";
        if (problem == "badItem") answers["items"] = "[{\"amount\":\"1\"},{\"amount\":\"x\"}]";
        if (problem == "tooFewItems") answers["items"] = "[]";
        if (problem == "unknownKey") answers["other"] = "1";
        var request = fixture.Request(answers);

        var rejected = await fixture.Sink.CaptureConversationAsync(request, null, CancellationToken.None);
        var replay = await fixture.Sink.CaptureConversationAsync(request, null, CancellationToken.None);

        Assert.Equal(FormRecordErrors.InvalidResponse.Code, rejected.ErrorCode);
        Assert.Equal(key is null ? (Guid?)null : questions.Single(question => question.Key == key).FieldId, rejected.RejectedFieldId);
        Assert.Equal(row, rejected.RejectedRow);
        Assert.Null(rejected.FixedValidation);
        Assert.Equal(rejected, replay);
        Assert.Empty(fixture.Repository.Records);
    }

    [Fact]
    public async Task A_fixed_validation_keeps_its_code_and_says_it_is_one()
    {
        var (fixture, questions) = Rows();
        var answers = Valid();
        answers["tax"] = "20-11111111-1";

        var rejected = await fixture.Sink.CaptureConversationAsync(fixture.Request(answers), null, CancellationToken.None);

        Assert.Equal(FormRecordErrors.TaxIdInvalid.Code, rejected.ErrorCode);
        Assert.Equal(questions.Single(question => question.Key == "tax").FieldId, rejected.RejectedFieldId);
        Assert.True(rejected.FixedValidation);
    }

    [Fact]
    public async Task A_complete_response_with_a_block_is_saved()
    {
        var (fixture, _) = Rows();

        var captured = await fixture.Sink.CaptureConversationAsync(fixture.Request(Valid()), null, CancellationToken.None);

        Assert.Equal("Completed", captured.State);
    }

    // The offer is built from what was sent, before anything limits the items: an item over the maximum does not even fit a receipt.
    [Theory]
    [InlineData(2)]
    [InlineData(100)]
    public async Task A_block_over_its_maximum_is_rejected_as_a_whole_before_what_its_offer_found(int item)
    {
        var (fixture, questions) = Rows();
        var group = questions.Single(question => question.Type == "group").FieldId;
        var amount = questions.Single(question => question.Key == "amount").FieldId;
        var answers = Valid();
        answers["items"] = JsonSerializer.Serialize(Enumerable.Range(0, item + 1).Select(_ => new { amount = "1" }));
        var unoffered = FieldErrors.On(FormRecordErrors.CatalogItemInactive, $"answers.{group:D}.{item}.{amount:D}");

        var rejected = await fixture.Sink.CaptureConversationAsync(fixture.Request(answers), unoffered, CancellationToken.None);

        Assert.Equal(FormRecordErrors.InvalidResponse.Code, rejected.ErrorCode);
        Assert.Equal(group, rejected.RejectedFieldId);
        Assert.Null(rejected.RejectedRow);
        Assert.Null(Assert.Single(fixture.Repository.Receipts).RejectedRow);
    }

    [Theory]
    [InlineData("channel")]
    [InlineData("app")]
    public async Task A_receipt_already_used_by_another_path_is_not_a_conversation(string path)
    {
        var fixture = Fixture();
        var request = Request(fixture);
        if (path == "app") await fixture.Sink.CaptureEntryAsync(request, CancellationToken.None);
        else await fixture.Sink.CaptureAsync(request, CancellationToken.None);

        var conversation = await fixture.Sink.CaptureConversationAsync(request, null, CancellationToken.None);

        Assert.Equal(FormRecordErrors.ReplayConflict.Code, conversation.ErrorCode);
        Assert.Single(fixture.Repository.Records);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_offer_that_cannot_be_built_is_rejected_on_its_question_and_item(bool inBlock)
    {
        var fixture = Fixture();
        var question = Guid.NewGuid();
        var path = inBlock ? $"answers.{Guid.NewGuid():D}.2.{question:D}" : $"answers.{question:D}";
        var unoffered = FieldErrors.On(FormRecordErrors.CatalogItemInactive, path);
        var request = Request(fixture);

        var rejected = await fixture.Sink.CaptureConversationAsync(request, unoffered, CancellationToken.None);
        var replay = await fixture.Sink.CaptureConversationAsync(request, null, CancellationToken.None);

        Assert.Equal(FormRecordErrors.CatalogItemInactive.Code, rejected.ErrorCode);
        Assert.Equal(question, rejected.RejectedFieldId);
        Assert.Equal(inBlock ? 2 : (int?)null, rejected.RejectedRow);
        Assert.Equal(rejected, replay);
        Assert.Empty(fixture.Repository.Records);
    }

    [Fact]
    public async Task A_lost_permission_is_said_before_an_offer_that_cannot_be_built()
    {
        var fixture = Fixture();
        fixture.Permission.Allowed = false;
        var unoffered = FieldErrors.On(FormRecordErrors.CatalogItemInactive, $"answers.{Guid.NewGuid():D}");

        var rejected = await fixture.Sink.CaptureConversationAsync(Request(fixture), unoffered, CancellationToken.None);

        Assert.Equal(FormRecordErrors.AuthorizationChanged.Code, rejected.ErrorCode);
    }
}
