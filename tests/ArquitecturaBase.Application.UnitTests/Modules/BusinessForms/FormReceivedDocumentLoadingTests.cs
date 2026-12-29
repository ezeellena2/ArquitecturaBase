using System.Text.Json;
using ArquitecturaBase.Application.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Channels;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms.Documents;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

// Task 8, decision 10: a channel reads documents only while some form published in a channel reads them, and a person loads one only
// with what the documents capabilities are offered by: an active account that completes forms. Without the owner, no form reads them.
public sealed class FormReceivedDocumentLoadingTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task With_a_form_that_reads_documents_a_person_who_completes_forms_can_load_one()
    {
        var f = new Fixture();
        f.Documents.AddForm([FormReceivedDocumentFixture.Question("decimal", "Monto")]);

        Assert.Equal(new StructuredDocumentLoading(true, true), await f.Guard.FindLoadingAsync(f.Person, Ct));
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("inactive")]
    [InlineData("unknown")]
    public async Task Someone_who_cannot_complete_forms_still_learns_that_a_form_reads_documents(string who)
    {
        var f = new Fixture();
        f.Documents.AddForm([FormReceivedDocumentFixture.Question("decimal", "Monto")]);
        if (who == "permission") f.Permissions.Permissions[f.Person] = [BusinessFormsPermissions.Read, BusinessFormsPermissions.Manage];
        if (who == "inactive") await f.Users.ArrangeAsync(users => users.SetActiveAsync(f.Person, false, Ct));

        var loading = await f.Guard.FindLoadingAsync(who == "unknown" ? Guid.NewGuid() : f.Person, Ct);

        Assert.Equal(new StructuredDocumentLoading(true, false), loading);
    }

    [Fact]
    public async Task Forms_without_reading_only_in_the_app_or_with_it_off_read_no_document()
    {
        var f = new Fixture();
        f.Documents.AddForm([FormReceivedDocumentFixture.Question("decimal", "Monto")], reading: false);
        f.Documents.AddForm([FormReceivedDocumentFixture.Question("decimal", "Monto")], appOnly: true);
        var off = f.Documents.AddForm([FormReceivedDocumentFixture.Question("decimal", "Monto")]);
        f.Documents.Forms[f.Documents.Forms.IndexOf(off)] = off with
        {
            DocumentReadingJson = JsonSerializer.Serialize(new FormDocumentReading(false, "", []), JsonSerializerOptions.Web),
        };

        Assert.Equal(StructuredDocumentLoading.None, await f.Guard.FindLoadingAsync(f.Person, Ct));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_a_requested_send_can_be_recovered_when_the_form_was_unsendable_at_registration(bool requested)
    {
        var f = new Fixture();
        var now = f.Documents.Clock.GetUtcNow().UtcDateTime;
        var contents = new FormReceivedDocumentContentPolicy(f.Documents);
        var recorder = new FormReceivedDocumentRecorder(f.Documents, f.Documents, f.Documents, contents, f.Documents.Clock);
        var requestId = Guid.NewGuid();
        var request = new StructuredDocumentRegistrationRequest("channel", "source", f.Person, "es", now,
            new("copy.pdf", "file.pdf", "application/pdf", 10, new string('a', 64), 1))
        {
            SendRequestId = requestId, ReplyExpiresAtUtc = requested ? now.AddHours(1) : null,
        };
        var proposal = new FormDocumentPreparedProposal("sure", null, [new(Guid.NewGuid(), Guid.NewGuid(), 1, [])]);
        var document = recorder.Register(Guid.NewGuid(), "forms/documents/x.pdf", request,
            new(FormReceivedDocumentState.Proposed, null, proposal, true, new(null, StructuredDocumentReplyKind.NotSendable))).Value;
        Assert.Equal("notSendable", contents.ReadDetail(document.Id, Assert.Single(f.Documents.Events).ProtectedDetail));
        Assert.True(document.Discard(document.Revision, now).IsSuccess);
        Assert.True(document.Reopen(document.Revision, now).IsSuccess);
        Assert.Null(document.ReplyExpiresAtUtc);
        var decisions = new BusinessFormDocumentDecisionSource(f.Guard, f.Documents, contents);
        Assert.Equal(requested, await decisions.WasNotSendableAsync("channel", "source", f.Person, requestId, Ct));
        Assert.False(await decisions.WasNotSendableAsync("channel", "source", f.Person, Guid.NewGuid(), Ct));
        Assert.Null(await decisions.FindAppliedChoiceAsync("channel", "source", f.Person, document.Id, Ct));
    }

    [Fact]
    public async Task A_channel_can_recover_the_decision_only_while_the_sender_can_still_load_documents()
    {
        var f = new Fixture();
        var now = f.Documents.Clock.GetUtcNow().UtcDateTime;
        var document = FormReceivedDocument.Receive(Guid.NewGuid(), "channel", "source", f.Person, now, "forms/documents/x.pdf",
            "file.pdf", "application/pdf", 10, new string('a', 64), 1, now.AddHours(1)).Value;
        Assert.True(document.Propose(Guid.NewGuid(), Guid.NewGuid(), [1], notSendable: true).IsSuccess);
        f.Documents.Documents.Add(document);
        var decisions = new BusinessFormDocumentDecisionSource(f.Guard, f.Documents, new(f.Documents));
        var requestId = Guid.NewGuid();
        Task<bool> Recover() => decisions.WasNotSendableAsync("channel", "source", f.Person, requestId, Ct);
        Task<StructuredDocumentAppliedChoice?> Choice() => decisions.FindAppliedChoiceAsync("channel", "source", f.Person, document.Id, Ct);

        Assert.False(await Recover());
        Assert.Null(await Choice());
        var legacy = f.Documents.Protect(document.Id, FormReceivedDocumentRecorder.DetailKind, JsonSerializer.Serialize("notSendable"));
        var contents = new FormReceivedDocumentContentPolicy(f.Documents);
        Assert.Equal("notSendable", contents.ReadDetail(document.Id, legacy));
        Assert.Null(contents.ReadChoice(document.Id, legacy));
        Assert.False(contents.WasNotSendable(new(document.Id, legacy), requestId));
        var original = f.Documents.Protect(document.Id, FormReceivedDocumentRecorder.DetailKind,
            FormReceivedDocumentContentPolicy.Serialize(new FormReceivedDocumentEventDetail("notSendable", null, requestId)));
        f.Documents.Add(FormReceivedDocumentEvent.Record(document.Id, FormReceivedDocumentEventKind.Received, null, now, original).Value);
        Assert.True(await Recover());
        Assert.False(contents.WasNotSendable(new(Guid.NewGuid(), original), requestId));
        var receipt = new StructuredDocumentAppliedChoice(Guid.NewGuid(), document.DefinitionId!.Value);
        var detail = f.Documents.Protect(document.Id, FormReceivedDocumentRecorder.DetailKind,
            FormReceivedDocumentContentPolicy.Serialize(new FormReceivedDocumentEventDetail("notSendable", receipt)));
        f.Documents.Add(FormReceivedDocumentEvent.Record(document.Id, FormReceivedDocumentEventKind.FormChosen, null, now, detail).Value);
        Assert.Equal(receipt, await Choice());
        Assert.False(contents.WasNotSendable(new(document.Id, detail), receipt.ChoiceId));
        Assert.Null(contents.ReadChoice(Guid.NewGuid(), detail));
        Assert.Null(await decisions.FindAppliedChoiceAsync("another", "source", f.Person, document.Id, Ct));
        Assert.Null(await decisions.FindAppliedChoiceAsync("channel", "another", f.Person, document.Id, Ct));
        Assert.Null(await decisions.FindAppliedChoiceAsync("channel", "source", f.Person, Guid.NewGuid(), Ct));
        var other = f.Users.AddUser("other@example.invalid").Id;
        f.Permissions.Permissions[other] = [BusinessFormsPermissions.RecordsCreate];
        Assert.Null(await decisions.FindAppliedChoiceAsync("channel", "source", other, document.Id, Ct));
        f.Permissions.Permissions[f.Person] = [];
        Assert.False(await Recover());
        Assert.Null(await Choice());
        f.Permissions.Permissions[f.Person] = [BusinessFormsPermissions.RecordsCreate];
        await f.Users.ArrangeAsync(users => users.SetActiveAsync(f.Person, false, Ct));
        Assert.False(await Recover());
        Assert.Null(await Choice());
    }

    [Fact]
    public async Task Without_the_owner_no_form_reads_documents()
    {
        var loading = await new UnavailableStructuredDocumentChannel().FindLoadingAsync(Guid.NewGuid(), Ct);

        Assert.Equal(StructuredDocumentLoading.None, loading);
        Assert.Equal((false, false), (loading.AnyFormReads, loading.CanLoad));
    }

    private sealed class Fixture
    {
        public FormReceivedDocumentFixture Documents { get; } = new();
        public InMemoryUserAccounts Users { get; } = new();
        public FakePermissionService Permissions { get; } = new();
        public FormReceivedDocumentAccessGuard Guard { get; }
        public Guid Person { get; }

        public Fixture()
        {
            Person = Users.AddUser("person@example.invalid").Id;
            Permissions.Permissions[Person] = [BusinessFormsPermissions.RecordsCreate];
            Guard = new(new FakeCurrentUser(), Users, Permissions, Documents);
        }
    }
}
