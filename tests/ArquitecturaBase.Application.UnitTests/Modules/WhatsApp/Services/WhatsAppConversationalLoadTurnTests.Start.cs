using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

public sealed partial class WhatsAppConversationalLoadTurnTests
{
    [Fact]
    public async Task A_form_that_cannot_be_read_to_converse_is_sent_instead()
    {
        var arranged = await PrepareStartAsync();
        arranged.Proposals.Made = null;

        await CompleteStartAsync(arranged);

        AssertFlowSent(arranged);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_load_declined_or_with_another_offer_open_does_not_start(bool declined)
    {
        var arranged = await PrepareStartAsync();
        arranged.Host.Reader.Declined = declined;
        arranged.Host.Reader.HasUnresolvedOffer = !declined;

        await CompleteStartAsync(arranged);

        Assert.Null(arranged.Host.Reader.LastCount);
        AssertStartClosed(arranged);
    }

    [Fact]
    public async Task Starting_over_the_daily_offer_limit_goes_to_a_person()
    {
        var arranged = await PrepareStartAsync();
        arranged.Host.Reader.OfferCount = 2;

        await CompleteStartAsync(arranged);

        Assert.Equal(arranged.RequestId, arranged.Host.Reader.LastCount?.ExcludingRequestId);
        Assert.Null(arranged.Host.Conversation.Load);
        AssertHandedOff(arranged, "dailyOfferLimit");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task A_first_answer_over_six_messages_sends_the_form_or_goes_to_a_person(bool sendsForm, bool atLimit)
    {
        var arranged = await PrepareStartAsync(sendsForm);
        var host = arranged.Host;
        var tooLong = string.Join(' ', Enumerable.Repeat("palabra", 4000));
        arranged.Proposals.Made = Made(("motivo", tooLong), ("prioridad", "Alta"), ("cuando", "13/12/2026"));
        if (atLimit)
        {
            // An open load skips the initial offer check. Only the fallback to the Flow spends an offer.
            host.Conversation.Load = arranged.Load;
            host.Reader.OfferCount = 2;
        }

        await CompleteStartAsync(arranged);

        if (atLimit)
        {
            Assert.Equal(arranged.RequestId, host.Reader.LastCount?.ExcludingRequestId);
            AssertLoad(arranged, WhatsAppConversationalLoadState.Paused, 0);
            AssertHandedOff(arranged, "dailyOfferLimit");
        }
        else if (sendsForm) AssertFlowSent(arranged);
        else
        {
            Assert.Null(host.Conversation.Load);
            AssertHandedOff(arranged, "assistantFailed");
        }
    }

    [Fact]
    public async Task A_load_that_cannot_start_closes_in_silence()
    {
        var arranged = await PrepareStartAsync();
        arranged.Source.CanCreate = false;

        await CompleteStartAsync(arranged);

        Assert.Equal(arranged.RequestId, arranged.Host.Reader.LastCount?.ExcludingRequestId);
        AssertStartClosed(arranged);
    }

    private static async Task<Arranged> PrepareStartAsync(bool sendsForm = true)
    {
        var arranged = await BuildAsync(values: [("motivo", "Corte")]);
        var host = arranged.Host;
        host.Conversation.Load = null;
        host.Assistant.ResetCalls();
        host.Context.Agents.Agent = arranged.Agents.Agent = Agent();
        host.Context.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstQuiet);
        var previous = Guid.NewGuid();
        host.Reader.ChangeRequest = previous;
        var work = (await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct)).Value!;
        Assert.True(work.ShouldSubmit);
        Assert.Equal(previous, work.Operation!.PreviousRequestId);
        Assert.Equal(work.RequestId, work.Operation.RequestId);
        Assert.DoesNotContain(WhatsAppAssistantAccessPolicy.LoadProposal, work.Operation.Context.AllowedCapabilities);
        var prefill = Conversed(arranged);
        if (!sendsForm) host.Forms.Prefill = prefill with { Form = prefill.Form with { SendsChannelForm = false } };
        return arranged with { RequestId = work.RequestId };
    }

    private static async Task CompleteStartAsync(Arranged arranged)
    {
        var host = arranged.Host;
        var commits = host.UnitOfWork.Commits;
        var existing = host.Conversation.Load;

        var result = await ProposeFormAsync(arranged);

        Assert.True(result.IsSuccess);
        Assert.Equal(commits + 1, host.UnitOfWork.Commits);
        var row = Assert.Single(host.Requests.Rows);
        Assert.Equal(arranged.RequestId, row.RequestId);
        Assert.Equal(host.Reader.ChangeRequest, row.PreviousRequestId);
        var start = (Starting: true, host.Forms.Prefill.Value.Form.VersionId);
        Assert.Equal(existing is null ? [start] : new[] { start, (false, existing.VersionId) },
            arranged.Proposals.Requests.Select(request => (request.Starting, request.VersionId)));
    }

    private static void AssertStartClosed(Arranged arranged)
    {
        Assert.Null(arranged.Host.Conversation.Load);
        Assert.Equal(WhatsAppConversationMode.Assistant, arranged.Host.Context.Contact.Mode);
        AssertBlocked(arranged, null);
        AssertSilent(arranged, canceled: true);
    }

    private static void AssertFlowSent(Arranged arranged)
    {
        var host = arranged.Host;
        Assert.Null(host.Conversation.Load);
        Assert.Equal(WhatsAppConversationMode.Assistant, host.Context.Contact.Mode);
        Assert.False(host.Context.Contact.NeedsPerson);
        Assert.Null(host.Context.Contact.HandoffReasonCode);
        var form = host.Forms.Prefill.Value.Form;
        var session = Assert.Single(host.Sessions.Rows);
        Assert.Equal((form.DefinitionId, form.VersionId, arranged.ContactId), (session.DefinitionId, session.VersionId, session.ContactId));
        var outgoing = Assert.Single(host.Conversation.Outgoing);
        Assert.Equal(WhatsAppOutgoingMessageState.Pending, outgoing.State);
        Assert.Equal(WhatsAppOutgoingMessageKind.Flow, outgoing.Kind);
        Assert.Equal(session.Id, outgoing.FlowSessionId);
        Assert.Equal(arranged.RequestId, outgoing.RequestId);
        Assert.Equal("Te preparé el formulario «Visita» para que lo completes.", outgoing.Body);
        Assert.Empty(outgoing.QuickReplies);
        var row = Assert.Single(host.Requests.Rows);
        Assert.Equal(WhatsAppAssistantRequestState.Sent, row.State);
        Assert.Equal(form.DefinitionId, row.DefinitionId);
        Assert.Equal(outgoing.Id, row.OutgoingId);
        Assert.Null(row.ChangeRequestId);
        AssertNoMoreWork(arranged, canceled: false);
    }
}
