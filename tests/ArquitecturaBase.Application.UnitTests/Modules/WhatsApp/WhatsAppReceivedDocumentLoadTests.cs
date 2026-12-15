using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp;

// AB-338, E5 (rule 2): a load in course takes the chat's photos and documents. One is downloaded at once, without waiting for a request
// and whoever sends it, so the load can attach it; attaching never reads, so it is read only as it would be without the load. One that
// cannot be opened is answered once with its reason, as today, and never reaches the load.
public sealed class WhatsAppReceivedDocumentLoadTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task With_a_load_in_course_a_photo_without_a_request_is_copied_at_once_and_kept_unread_for_someone_who_neither_loads_nor_builds()
    {
        var f = new WhatsAppReceivedDocumentFixture(caption: null, contentType: "image/jpeg", fileName: null) { Loading = StructuredDocumentLoading.None };
        f.Preparation = WhatsAppReceivedDocumentFixture.Prepared(StructuredDocumentKind.Jpeg, f.Content);
        f.StartLoad();

        Assert.True((await f.Dispatch.PrepareAsync(f.Contact.Id, Ct)).IsSuccess);

        Assert.Equal((1, WhatsAppDocumentState.Stored, f.Key(".jpg"), (Guid?)null, (DateTime?)null),
            (f.Downloads, f.Message.DocumentState, f.Message.DocumentStorageKey, f.Message.DocumentRequestId, f.Message.DocumentRequestAwaitedUntilUtc));
        Assert.Equal(f.Content, await f.StoredAsync(f.Key(".jpg")));
        Assert.Empty(f.Replies);
        Assert.Empty(f.Registrations);
    }

    [Fact]
    public async Task With_a_load_in_course_a_pdf_is_copied_unread_where_the_installation_does_not_read_documents()
    {
        var f = new WhatsAppReceivedDocumentFixture(caption: null) { Loading = StructuredDocumentLoading.None, InstallationReadsDocuments = false };
        f.StartLoad();

        Assert.True((await f.Dispatch.PrepareAsync(f.Contact.Id, Ct)).IsSuccess);

        Assert.Equal((1, WhatsAppDocumentState.Stored, f.Key(), (Guid?)null), (f.Downloads, f.Message.DocumentState, f.Message.DocumentStorageKey,
            f.Message.DocumentRequestId));
        Assert.Empty(f.Replies);
    }

    [Fact]
    public async Task With_a_load_in_course_a_document_is_read_as_it_would_be_without_it()
    {
        var f = new WhatsAppReceivedDocumentFixture(caption: null);
        f.StartLoad();

        Assert.True((await f.Dispatch.PrepareAsync(f.Contact.Id, Ct)).IsSuccess);

        Assert.Equal((1, WhatsAppDocumentState.Reading), (f.Downloads, f.Message.DocumentState));
        Assert.NotNull(f.Message.DocumentRequestId);
    }

    // The load of another link is not this person's: what is done with the document is what it was without it.
    [Fact]
    public async Task A_load_of_another_link_changes_nothing()
    {
        var f = new WhatsAppReceivedDocumentFixture(caption: null) { Loading = StructuredDocumentLoading.None, MayAuthor = true };
        f.StartLoad(f.Contact.LinkRevision + 1);

        Assert.True((await f.Dispatch.PrepareAsync(f.Contact.Id, Ct)).IsSuccess);

        Assert.Equal((0, WhatsAppDocumentState.Pending, (DateTime?)f.Message.OccurredAtUtc.AddMinutes(10)),
            (f.Downloads, f.Message.DocumentState, f.Message.DocumentRequestAwaitedUntilUtc));
    }

    [Fact]
    public async Task With_a_load_in_course_a_file_that_cannot_be_opened_is_answered_once_with_its_reason()
    {
        var f = new WhatsAppReceivedDocumentFixture(caption: null)
        {
            Loading = StructuredDocumentLoading.None,
            Preparation = StructuredAttachmentPreparation.Rejected(StructuredAttachmentRejection.Unreadable, StructuredAttachmentFileKind.Pdf),
        };
        f.StartLoad();

        Assert.True((await f.Dispatch.PrepareAsync(f.Contact.Id, Ct)).IsSuccess);
        Assert.True((await f.Dispatch.PrepareAsync(f.Contact.Id, Ct)).IsSuccess);

        Assert.Equal((WhatsAppDocumentState.Rejected, "unreadable"), (f.Message.DocumentState, f.Message.DocumentFailureCode));
        Assert.Equal("No pude abrir el archivo. Mandámelo de nuevo como PDF o como foto.", Assert.Single(f.Replies).Body);
    }

    [Theory]
    [InlineData("quota")]
    [InlineData("failed")]
    public async Task With_a_load_in_course_a_stored_copy_whose_reading_fails_or_hits_quota_falls_back_to_stored_without_inbox_or_quota_reply(string failure)
    {
        var f = new WhatsAppReceivedDocumentFixture(caption: null);
        f.StartLoad();
        var work = (await f.Dispatch.PrepareAsync(f.Contact.Id, Ct)).Value!;
        var outcome = failure == "quota"
            ? Result.Failure<AssistantOperationResponse>(
                Error.TooManyRequests("Ai.Assistant.QuotaExceeded", "Quota.", new Dictionary<string, object?> { ["retryAfter"] = 3600 }))
            : Result.Success(new AssistantOperationResponse(work.RequestId, "failed", null, null, "Ai.Assistant.Failed"));

        Assert.True((await f.Dispatch.CompleteAsync(f.Contact.Id, work.RequestId, outcome, Ct)).IsSuccess);

        Assert.Equal((WhatsAppDocumentState.Stored, f.Key(), (string?)null),
            (f.Message.DocumentState, f.Message.DocumentStorageKey, f.Message.DocumentReadingJson));
        Assert.Equal(failure == "quota" ? WhatsAppReceivedDocumentPreparationPolicy.QuotaCode : "Ai.Assistant.Failed", f.Message.DocumentFailureCode);
        Assert.Empty(f.Registrations);
        Assert.Empty(f.Replies);
    }
}
