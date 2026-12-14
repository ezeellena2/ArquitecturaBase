using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

// AB-338, regla 6: the capture of a response loaded conversing through a channel is its own mode.
public sealed class FormConversationRecordTests
{
    private static BusinessFormCaptureFixture Fixture() => new("shortText", required: false);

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
