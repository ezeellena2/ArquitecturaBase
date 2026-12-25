using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

// IA3-A: a summary's buttons create the draft, wait for a change or say that the proposal changed; only the latest one counts.
public sealed class WhatsAppAssistantAuthoringTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Arranged(WhatsAppAssistantSuggestionFixture Host, WhatsAppAssistantDispatchService Dispatch,
        WhatsAppAssistantAuthoringService Taps, Owner Owner, WhatsAppAssistantRequest Summary);

    private static async Task<Arranged> SummarizedAsync(string capability = "forms.authoring.propose-form", bool afterNoReply = false)
    {
        var host = await WhatsAppAssistantSuggestionFixture.ReadyAsync();
        var owner = new Owner(host);
        var automatic = new WhatsAppAssistantAutomaticPolicy(WhatsAppAssistantAcceptanceFixture.Create(host), host.Reader, host.Context.Clock, host.Conversation,
            host.Messages, new(owner, owner, owner, host.Reader, WhatsAppAssistantAcceptanceFixture.CreateDocuments(host), WhatsAppAssistantAcceptanceFixture.CreateSpreadsheets(host),
                WhatsAppAssistantAcceptanceFixture.CreateLoads(host)), new(host.Reader, host.Agents, host.Context.Clock),
            WhatsAppAssistantAcceptanceFixture.CreateReply(host));
        var dispatch = new WhatsAppAssistantDispatchService(host.Context.Policy, new(host.Reader, host.Assistant, host.Forms, host.Context.Clock, host.Presentation),
            host.Reader, host.Requests, host.Conversation, host.UnitOfWork, automatic, NullLogger<WhatsAppAssistantDispatchService>.Instance);
        var taps = new WhatsAppAssistantAuthoringService(host.Reader, host.Requests, host.Conversation, host.UnitOfWork, automatic,
            new(host.Reader, host.Assistant, owner, owner), host.Context.Clock, NullLogger<WhatsAppAssistantAuthoringService>.Instance);
        host.Requests.Rows.Clear(); host.Reader.Reference = null; host.Context.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        var work = await dispatch.PrepareAsync(host.Context.Contact.Id, Ct);
        var id = work.Value!.RequestId;
        host.Assistant.Outcome = host.Assistant.Outcome.Value with { RequestId = id,
            Proposal = host.Assistant.Outcome.Value.Proposal! with { Capability = new(capability, 1) },
            Provenance = host.Assistant.Outcome.Value.Provenance! with { ChannelId = "whatsapp-assistant" } };
        if (afterNoReply)
        {
            var made = host.Assistant.Outcome.Value.Proposal!;
            var quiet = made with { Id = Guid.NewGuid(), Capability = new("whatsapp.reply", 2),
                Payload = new WhatsAppAssistantReplyPayload("noReply", "fallback", null, null, "Saludo", null, null, null, null) };
            host.Assistant.Outcome = host.Assistant.Outcome.Value with { Proposal = quiet, Proposals = [quiet, made] };
        }

        Assert.True((await dispatch.CompleteAsync(host.Context.Contact.Id, id, host.Assistant.Outcome, Ct)).IsSuccess);
        var summary = Assert.Single(host.Requests.Rows);
        Assert.Equal(WhatsAppAssistantRequestState.Sent, summary.State);
        host.Reader.LatestAuthoringRequest = summary.RequestId;
        return new(host, dispatch, taps, owner, summary);
    }

    private static void Tap(Arranged arranged, string action, Guid? requestId = null) => arranged.Host.Reader.AuthoringTap =
        new(Guid.NewGuid(), "wamid.fictitious-tap", WhatsAppAssistantAuthoringReplyCodec.Encode(requestId ?? arranged.Summary.RequestId, arranged.Summary.ProposalId!.Value, action),
            arranged.Host.Context.Clock.GetUtcNow().UtcDateTime);

    // AB-352: next to a «No responder» the proposal is not the first one the operation keeps, and its button still finds it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Creating_lets_the_owner_create_it_outside_the_channel_transaction_and_replies_with_its_link(bool afterNoReply)
    {
        var arranged = await SummarizedAsync(afterNoReply: afterNoReply);
        Tap(arranged, WhatsAppAssistantAuthoringReplyCodec.Create);
        Assert.True((await arranged.Taps.ProcessTapAsync(arranged.Host.Context.Contact.Id, Ct)).IsSuccess);
        var request = Assert.Single(arranged.Owner.Created);
        Assert.Equal((arranged.Summary.ProposalId, "whatsapp-assistant"), (request.Proposal.Id, request.Context.ChannelId));
        // The owner keeps the operation's request with what it creates (IA, Stage 2).
        Assert.Equal(arranged.Summary.RequestId, request.RequestId);
        var reply = arranged.Host.Requests.Rows.Single(row => row.SourceMessageId == arranged.Host.Reader.AuthoringTap!.Id);
        Assert.Equal((WhatsAppAssistantRequestState.Sent, (Guid?)null), (reply.State, reply.ChangeRequestId));
        var outgoing = arranged.Host.Conversation.Outgoing.Single(row => row.Id == reply.OutgoingId);
        Assert.Equal(WhatsAppOutgoingMessageKind.Text, outgoing.Kind);
        Assert.Equal($"Listo: armé el borrador Lectura de medidores. Revisalo y publicalo desde la app: https://business.example.test/formularios/{arranged.Owner.CreatedId:D}", outgoing.Body);
    }

    [Fact]
    public async Task Changing_something_waits_for_the_change_and_the_next_message_continues_that_operation()
    {
        var arranged = await SummarizedAsync();
        Tap(arranged, WhatsAppAssistantAuthoringReplyCodec.Change);
        Assert.True((await arranged.Taps.ProcessTapAsync(arranged.Host.Context.Contact.Id, Ct)).IsSuccess);
        var reply = arranged.Host.Requests.Rows.Single(row => row.SourceMessageId == arranged.Host.Reader.AuthoringTap!.Id);
        Assert.Equal(arranged.Summary.RequestId, reply.ChangeRequestId);
        Assert.Equal("Decime qué cambio, por escrito o con un audio.", arranged.Host.Conversation.Outgoing.Single(row => row.Id == reply.OutgoingId).Body);
        Assert.Empty(arranged.Owner.Created);
        arranged.Host.Reader.ChangeRequest = reply.ChangeRequestId;
        arranged.Host.Reader.Source = new(Guid.NewGuid(), arranged.Host.Context.Contact.Id, "Fictitious change: add the date",
            arranged.Host.Context.Clock.GetUtcNow().UtcDateTime, arranged.Host.Context.Clock.GetUtcNow().UtcDateTime.AddDays(90));
        var work = await arranged.Dispatch.PrepareAsync(arranged.Host.Context.Contact.Id, Ct);
        Assert.Equal(arranged.Summary.RequestId, work.Value!.Operation!.PreviousRequestId);
        Assert.Equal(arranged.Summary.RequestId, arranged.Host.Requests.Rows.Single(row => row.RequestId == work.Value.RequestId).PreviousRequestId);
    }

    // IA, Stage 2: an import's button reads the operation again and answers with the link its owner builds; it creates nothing.
    [Fact]
    public async Task Reviewing_an_import_replies_with_the_link_to_its_import_in_the_app_and_creates_nothing()
    {
        var arranged = await SummarizedAsync("forms.authoring.propose-import");
        Tap(arranged, WhatsAppAssistantAuthoringReplyCodec.Review);
        Assert.True((await arranged.Taps.ProcessTapAsync(arranged.Host.Context.Contact.Id, Ct)).IsSuccess);
        var reply = arranged.Host.Requests.Rows.Single(row => row.SourceMessageId == arranged.Host.Reader.AuthoringTap!.Id);
        Assert.Equal((WhatsAppAssistantRequestState.Sent, (Guid?)null), (reply.State, reply.ChangeRequestId));
        var outgoing = arranged.Host.Conversation.Outgoing.Single(row => row.Id == reply.OutgoingId);
        Assert.Equal(WhatsAppOutgoingMessageKind.Text, outgoing.Kind);
        Assert.Equal($"Revisá la importación desde la app: https://business.example.test/catalogos/{arranged.Owner.CatalogId:D}?pedido={arranged.Summary.RequestId:N}&propuesta={arranged.Summary.ProposalId:N}",
            outgoing.Body);
        Assert.Empty(arranged.Owner.Created);
    }

    [Fact]
    public async Task A_review_button_of_an_earlier_summary_says_that_it_changed_and_a_review_that_is_no_import_cannot_open()
    {
        var arranged = await SummarizedAsync("forms.authoring.propose-import");
        arranged.Host.Reader.LatestAuthoringRequest = Guid.NewGuid();
        Tap(arranged, WhatsAppAssistantAuthoringReplyCodec.Review);
        await arranged.Taps.ProcessTapAsync(arranged.Host.Context.Contact.Id, Ct);
        var stale = arranged.Host.Requests.Rows.Single(row => row.SourceMessageId == arranged.Host.Reader.AuthoringTap!.Id);
        Assert.Equal("Esa propuesta ya cambió. Usá los botones de la última.", arranged.Host.Conversation.Outgoing.Single(row => row.Id == stale.OutgoingId).Body);

        var form = await SummarizedAsync();
        Tap(form, WhatsAppAssistantAuthoringReplyCodec.Review);
        await form.Taps.ProcessTapAsync(form.Host.Context.Contact.Id, Ct);
        var reply = form.Host.Requests.Rows.Single(row => row.SourceMessageId == form.Host.Reader.AuthoringTap!.Id);
        Assert.StartsWith("No pude abrir la importación.", form.Host.Conversation.Outgoing.Single(row => row.Id == reply.OutgoingId).Body, StringComparison.Ordinal);
        Assert.Empty(form.Owner.Created);
    }

    [Fact]
    public async Task A_button_of_an_earlier_proposal_says_that_it_changed_and_creates_nothing()
    {
        var arranged = await SummarizedAsync();
        arranged.Host.Reader.LatestAuthoringRequest = Guid.NewGuid();
        Tap(arranged, WhatsAppAssistantAuthoringReplyCodec.Create);
        Assert.True((await arranged.Taps.ProcessTapAsync(arranged.Host.Context.Contact.Id, Ct)).IsSuccess);
        var reply = arranged.Host.Requests.Rows.Single(row => row.SourceMessageId == arranged.Host.Reader.AuthoringTap!.Id);
        Assert.Equal("Esa propuesta ya cambió. Usá los botones de la última.", arranged.Host.Conversation.Outgoing.Single(row => row.Id == reply.OutgoingId).Body);
        Assert.Empty(arranged.Owner.Created);
    }

    // H20: whoever has the phone after the number was unlinked cannot create the draft in the account's name: the link is compared
    // before the owner creates, as a case's buttons do, and the transaction repeats it.
    [Fact]
    public async Task Creating_after_the_number_was_unlinked_creates_nothing_and_answers_nothing()
    {
        var arranged = await SummarizedAsync();
        arranged.Host.Context.Contact.UnlinkUser();
        arranged.Host.Reader.CurrentLink = false;
        Tap(arranged, WhatsAppAssistantAuthoringReplyCodec.Create);

        Assert.True((await arranged.Taps.ProcessTapAsync(arranged.Host.Context.Contact.Id, Ct)).IsSuccess);

        Assert.Empty(arranged.Owner.Created);
        Assert.DoesNotContain(arranged.Host.Requests.Rows, row => row.SourceMessageId == arranged.Host.Reader.AuthoringTap!.Id);
    }

    [Fact]
    public async Task An_owner_refusal_replies_that_it_could_not_be_built()
    {
        var arranged = await SummarizedAsync();
        arranged.Owner.Failure = true;
        Tap(arranged, WhatsAppAssistantAuthoringReplyCodec.Create);
        await arranged.Taps.ProcessTapAsync(arranged.Host.Context.Contact.Id, Ct);
        var reply = arranged.Host.Requests.Rows.Single(row => row.SourceMessageId == arranged.Host.Reader.AuthoringTap!.Id);
        Assert.StartsWith("No pude armarlo.", arranged.Host.Conversation.Outgoing.Single(row => row.Id == reply.OutgoingId).Body, StringComparison.Ordinal);
    }

    // F22: a refusal the person can act on is said, not the general «No pude armarlo».
    [Theory]
    [InlineData("Forms.Definition.NameTaken", "Ya hay uno con ese nombre.")]
    [InlineData("Forms.Catalog.NameTaken", "Ya hay uno con ese nombre.")]
    [InlineData("Forms.Definition.CatalogUnavailable", "Un catálogo que usa la propuesta ya no está disponible.")]
    [InlineData("Forms.Definition.Forbidden", "Tu cuenta no puede armar formularios ni catálogos.")]
    public async Task An_owner_refusal_with_a_known_reason_replies_with_it(string code, string expected)
    {
        var arranged = await SummarizedAsync();
        arranged.Owner.Refusal = code == "Forms.Definition.Forbidden" ? Error.Forbidden(code, "Forbidden.") : Error.Validation(code, "Refused.");
        Tap(arranged, WhatsAppAssistantAuthoringReplyCodec.Create);
        await arranged.Taps.ProcessTapAsync(arranged.Host.Context.Contact.Id, Ct);
        var reply = arranged.Host.Requests.Rows.Single(row => row.SourceMessageId == arranged.Host.Reader.AuthoringTap!.Id);
        Assert.StartsWith(expected, arranged.Host.Conversation.Outgoing.Single(row => row.Id == reply.OutgoingId).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_tap_on_an_unknown_proposal_is_only_marked_and_without_a_tap_nothing_happens()
    {
        var arranged = await SummarizedAsync();
        var outgoing = arranged.Host.Conversation.Outgoing.Count;
        Assert.True((await arranged.Taps.ProcessTapAsync(arranged.Host.Context.Contact.Id, Ct)).IsSuccess);
        arranged.Host.Reader.AuthoringTap = new(Guid.NewGuid(), "wamid.other", WhatsAppAssistantAuthoringReplyCodec.Encode(arranged.Summary.RequestId, Guid.NewGuid(),
            WhatsAppAssistantAuthoringReplyCodec.Create), arranged.Host.Context.Clock.GetUtcNow().UtcDateTime);
        Assert.True((await arranged.Taps.ProcessTapAsync(arranged.Host.Context.Contact.Id, Ct)).IsSuccess);
        Assert.Equal(outgoing, arranged.Host.Conversation.Outgoing.Count);
        Assert.Single(arranged.Host.Requests.Rows);
        Assert.Empty(arranged.Owner.Created);
    }

    [Theory]
    [InlineData("FORM_AUTHORING:")]
    [InlineData("FORM_ASSISTANT:00000000000000000000000000000000:00000000000000000000000000000000:create")]
    [InlineData("FORM_AUTHORING:0193f2c47a1e7c109d4e2b1f3a4c5d6e:0193f2c47a1e7c109d4e2b1f3a4c5d6f:delete")]
    [InlineData("FORM_AUTHORING:00000000000000000000000000000000:0193f2c47a1e7c109d4e2b1f3a4c5d6f:create")]
    public void The_button_id_is_closed_and_round_trips(string invalid)
    {
        var requestId = Guid.NewGuid(); var proposalId = Guid.NewGuid();
        Assert.True(WhatsAppAssistantAuthoringReplyCodec.TryParse(WhatsAppAssistantAuthoringReplyCodec.Encode(requestId, proposalId, WhatsAppAssistantAuthoringReplyCodec.Change),
            out var request, out var proposal, out var action));
        Assert.Equal((requestId, proposalId, WhatsAppAssistantAuthoringReplyCodec.Change), (request, proposal, action));
        Assert.True(WhatsAppAssistantAuthoringReplyCodec.TryParse(WhatsAppAssistantAuthoringReplyCodec.Encode(requestId, proposalId, WhatsAppAssistantAuthoringReplyCodec.Review),
            out _, out _, out var review));
        Assert.Equal(WhatsAppAssistantAuthoringReplyCodec.Review, review);
        Assert.False(WhatsAppAssistantAuthoringReplyCodec.TryParse(invalid, out _, out _, out _));
    }

    // The owner summarizes and, only from the button, creates; the origin is the app's public web origin.
    private sealed class Owner(WhatsAppAssistantSuggestionFixture host) : IStructuredAuthoringProposalChannel, IStructuredMissingFormRequestSink, IPublicOrigin
    {
        public List<StructuredAuthoringProposalRequest> Created { get; } = [];
        public Guid CreatedId { get; } = Guid.NewGuid();
        public Guid CatalogId { get; } = Guid.NewGuid();
        public bool Failure { get; set; }
        public Error? Refusal { get; set; }
        public Uri? Value => new("https://business.example.test/");
        // An import's path names the operation and the proposal, as the owner builds it.
        public StructuredAuthoringSummary? Summarize(Guid requestId, AssistantObservedProposal proposal, string culture) =>
            proposal.Capability.Id == "forms.authoring.propose-import"
                ? new(StructuredAuthoringKind.Import, "Clientes", ["el código de la columna A (CUIT) y cada opción de la columna B (Razón social)"], 0)
                    { RowCount = 2, AppPath = $"/catalogos/{CatalogId:D}?pedido={requestId:N}&propuesta={proposal.Id:N}" }
                : new(StructuredAuthoringKind.Form, "Lectura de medidores · LEC", ["1. Lectura · número"], 0);
        public Task<Result<StructuredAuthoringCreatedResponse>> CreateAsync(StructuredAuthoringProposalRequest request, CancellationToken ct)
        {
            Assert.False(host.UnitOfWork.InTransaction);
            if (Refusal is { } refusal) return Task.FromResult(Result.Failure<StructuredAuthoringCreatedResponse>(refusal));
            if (Failure) return Task.FromResult(Result.Failure<StructuredAuthoringCreatedResponse>(WhatsAppAssistantErrors.Unavailable));
            Created.Add(request);
            return Task.FromResult(Result.Success(new StructuredAuthoringCreatedResponse(StructuredAuthoringKind.Form, CreatedId, "Lectura de medidores", $"/formularios/{CreatedId:D}")));
        }
        public Task<Result<StructuredMissingFormRequestCaptureResponse>> CaptureAsync(StructuredMissingFormRequestCaptureRequest request, CancellationToken ct) =>
            throw new NotSupportedException();
    }
}
