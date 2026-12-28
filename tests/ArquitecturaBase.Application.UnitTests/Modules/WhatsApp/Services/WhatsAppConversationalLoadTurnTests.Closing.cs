using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

public sealed partial class WhatsAppConversationalLoadTurnTests
{
    [Fact]
    public async Task A_message_of_neither_a_load_nor_an_always_form_has_no_server_answer()
    {
        var arranged = await BuildAsync();
        var host = arranged.Host;
        host.Conversation.Load = null;
        host.Assistant.ResetCalls();
        var work = (await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct)).Value!;
        Assert.True(work.ShouldSubmit);
        Assert.Equal(work.RequestId, work.Operation!.RequestId);
        var row = Assert.Single(host.Requests.Rows);
        Assert.False(row.IsAlways);
        var transactions = host.UnitOfWork.Transactions;

        var result = await arranged.Dispatch.CompleteConfiguredAsync(arranged.ContactId, work.RequestId, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(transactions, host.UnitOfWork.Transactions);
        Assert.Same(row, Assert.Single(host.Requests.Rows));
        Assert.Equal(WhatsAppAssistantRequestState.Pending, row.State);
        Assert.Null(row.DecidedAtUtc);
        Assert.Null(row.OutgoingId);
        Assert.Null(host.Conversation.Load);
        Assert.Empty(arranged.Proposals.Requests);
        AssertSilent(arranged);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_change_of_attention_while_the_server_answers_sends_nothing(bool tapFollowedByText)
    {
        var arranged = await BuildAsync(values: [("motivo", "Corte")]);
        arranged.Source.CanCreate = false;
        if (tapFollowedByText) Tapped(arranged, arranged.Load.Revision, 0, "Alta");
        var host = arranged.Host;
        var previous = await PrepareServerAnswerAsync(arranged);
        var row = Assert.Single(host.Requests.Rows);
        if (tapFollowedByText) FollowWithText(arranged);
        else host.Context.Contact.ChangeMode(WhatsAppConversationMode.Manual, host.Context.Operator.Id, host.Context.Clock.GetUtcNow().UtcDateTime);
        var commits = host.UnitOfWork.Commits;

        var result = await arranged.Dispatch.CompleteConfiguredAsync(arranged.ContactId, row.RequestId, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(commits + 1, host.UnitOfWork.Commits);
        Assert.Equal(tapFollowedByText ? WhatsAppConversationMode.Assistant : WhatsAppConversationMode.Manual, host.Context.Contact.Mode);
        AssertBlocked(arranged, tapFollowedByText ? previous : null);
        Assert.Empty(arranged.Proposals.Requests);
        AssertLoad(arranged, WhatsAppConversationalLoadState.InProgress, 0);
        AssertSilent(arranged);
    }

    [Fact]
    public async Task An_old_option_followed_by_another_message_is_replaced_without_an_answer()
    {
        var arranged = await BuildAsync(values: [("motivo", "Corte")]);
        Tapped(arranged, 1, 0, "Alta");
        var previous = await PrepareServerAnswerAsync(arranged);
        var row = Assert.Single(arranged.Host.Requests.Rows);
        FollowWithText(arranged);
        var commits = arranged.Host.UnitOfWork.Commits;

        var result = await arranged.Dispatch.CompleteConfiguredAsync(arranged.ContactId, row.RequestId, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(commits + 1, arranged.Host.UnitOfWork.Commits);
        AssertBlocked(arranged, previous);
        Assert.Empty(arranged.Proposals.Requests);
        AssertLoad(arranged, WhatsAppConversationalLoadState.InProgress, 0);
        AssertSilent(arranged);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_result_for_a_missing_or_closed_request_changes_nothing(bool missing)
    {
        var arranged = await PendingAsync("Alta", ("motivo", "Corte"));
        var host = arranged.Host;
        host.Assistant.ResetCalls();
        var row = Assert.Single(host.Requests.Rows);
        // The first read still sees Pending. The row disappears or closes before the lock.
        Assert.Equal(WhatsAppAssistantRequestState.Pending, host.Reader.Reference!.State);
        var now = host.Context.Clock.GetUtcNow().UtcDateTime;
        if (missing) host.Requests.Rows.Remove(row);
        else Assert.True(row.FinishWithoutReply(false, now));
        host.Context.Clock.Advance(TimeSpan.FromSeconds(1));
        var commits = host.UnitOfWork.Commits;

        var result = await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (Priority, "Alta", null));

        Assert.Single(arranged.Proposals.Requests);
        if (missing)
        {
            Assert.True(result.IsFailure);
            Assert.Equal(WhatsAppChatErrors.NotFound, result.Error);
            Assert.Equal(commits, host.UnitOfWork.Commits);
            Assert.Empty(host.Requests.Rows);
        }
        else
        {
            Assert.True(result.IsSuccess);
            Assert.Equal(commits + 1, host.UnitOfWork.Commits);
            Assert.Same(row, Assert.Single(host.Requests.Rows));
            Assert.Equal(WhatsAppAssistantRequestState.NoReply, row.State);
            Assert.Equal(now, row.DecidedAtUtc);
            Assert.Null(row.OutgoingId);
            Assert.Null(row.ChangeRequestId);
        }
        AssertLoad(arranged, WhatsAppConversationalLoadState.InProgress, 1);
        AssertSilent(arranged);
    }

    [Fact]
    public async Task A_newer_message_keeps_the_load_and_sends_nothing()
    {
        var arranged = await PendingAsync("Alta", ("motivo", "Corte"));
        var host = arranged.Host;
        host.Assistant.ResetCalls();
        var previous = ContinuePendingRequest(arranged);
        arranged.Proposals.Made = Made(("motivo", "Corte"), ("prioridad", "Alta"));
        FollowWithText(arranged);
        var commits = host.UnitOfWork.Commits;

        var result = await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (Priority, "Alta", null));

        Assert.True(result.IsSuccess);
        Assert.Equal(commits + 1, host.UnitOfWork.Commits);
        Assert.Equal("Alta", Assert.Single(Assert.Single(arranged.Proposals.Requests).Changes).Value);
        AssertBlocked(arranged, previous);
        AssertLoad(arranged, WhatsAppConversationalLoadState.InProgress, 1);
        AssertSilent(arranged, canceled: true);
    }

    [Fact]
    public async Task A_form_that_cannot_be_read_goes_to_a_person()
    {
        var arranged = await PendingAsync("Alta", ("motivo", "Corte"));
        arranged.Host.Assistant.ResetCalls();
        arranged.Agents.Agent = Agent();
        arranged.Proposals.Made = null;
        var commits = arranged.Host.UnitOfWork.Commits;

        var result = await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (Priority, "Alta", null));

        Assert.True(result.IsSuccess);
        Assert.Equal(commits + 1, arranged.Host.UnitOfWork.Commits);
        Assert.False(Assert.Single(arranged.Proposals.Requests).Starting);
        AssertLoad(arranged, WhatsAppConversationalLoadState.Paused, 1);
        AssertHandedOff(arranged, "assistantFailed");
    }

    private static async Task<Guid> PrepareServerAnswerAsync(Arranged arranged)
    {
        var host = arranged.Host;
        host.Assistant.ResetCalls();
        var source = host.Reader.Source!;
        var message = WhatsAppMessage.Inbound(arranged.ContactId, "wamid.fictitious-load", source.Kind, source.Body, source.ReplyId, source.OccurredAtUtc);
        message.Classify(WhatsAppMessagePurpose.Business);
        message.MarkProcessed(source.OccurredAtUtc);
        message.SetInboundSequence(1);
        host.Messages.Messages.Add(message);
        host.Reader.Source = source with { Id = message.Id, WaMessageId = message.WaMessageId, InboundSequence = 1 };
        var work = (await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct)).Value!;
        Assert.False(work.ShouldSubmit);
        Assert.Null(work.Operation);
        Assert.Null(work.TypingMessageId);
        Assert.Equal(work.RequestId, Assert.Single(host.Requests.Rows).RequestId);
        Assert.Equal(message.Id, Assert.Single(host.Requests.Rows).SourceMessageId);
        return ContinuePendingRequest(arranged);
    }

    // Both endings are Blocked. Only replacement passes the previous operation to the next message.
    private static Guid ContinuePendingRequest(Arranged arranged)
    {
        var row = Assert.Single(arranged.Host.Requests.Rows);
        var previous = Guid.NewGuid();
        Assert.True(row.ContinueFrom(previous));
        arranged.Host.Reader.Reference = WhatsAppAssistantSuggestionPolicy.Reference(row);
        return previous;
    }

    private static void FollowWithText(Arranged arranged)
    {
        var reader = arranged.Host.Reader;
        var original = reader.Source!;
        reader.PinnedSource = original;
        reader.Source = original with
        {
            Id = Guid.NewGuid(), Kind = WhatsAppMessageKind.Text, Body = "Mejor baja", ReplyId = null,
            WaMessageId = "wamid.fictitious-followup", InboundSequence = original.InboundSequence + 1,
        };
    }

    private static void AssertLoad(Arranged arranged, WhatsAppConversationalLoadState state, int interpreted)
    {
        Assert.Same(arranged.Load, arranged.Host.Conversation.Load);
        Assert.Equal((state, 2L, interpreted), (arranged.Load.State, arranged.Load.Revision, arranged.Load.InterpretedCount));
        Assert.Equal(new KeyValuePair<string, string>("motivo", "Corte"), Assert.Single(arranged.Load.Values));
    }

    private static void AssertBlocked(Arranged arranged, Guid? continuation)
    {
        var row = Assert.Single(arranged.Host.Requests.Rows);
        Assert.Equal(WhatsAppAssistantRequestState.Blocked, row.State);
        Assert.Equal(continuation, row.ChangeRequestId);
        Assert.Null(row.DefinitionId);
        Assert.Null(row.OutgoingId);
        Assert.Null(row.ProposalId);
        Assert.Null(row.OutcomeJson);
    }

    private static void AssertSilent(Arranged arranged, bool canceled = false)
    {
        Assert.False(arranged.Host.Context.Contact.NeedsPerson);
        Assert.Null(arranged.Host.Context.Contact.HandoffReasonCode);
        Assert.Empty(arranged.Host.Conversation.Outgoing);
        Assert.Empty(arranged.Host.Sessions.Rows);
        Assert.All(arranged.Host.Messages.Messages, message =>
        {
            Assert.Null(message.AssistantProcessedAtUtc);
            Assert.Null(message.LoadTapOutcome);
        });
        AssertNoMoreWork(arranged, canceled);
    }

    private static void AssertNoMoreWork(Arranged arranged, bool canceled)
    {
        Assert.Empty(arranged.Outbox.Published);
        var assistant = arranged.Host.Assistant;
        Assert.Equal((0, 0), (assistant.Gets, assistant.Submits));
        if (canceled) Assert.Equal(arranged.RequestId, Assert.Single(assistant.Canceled).RequestId);
        else Assert.Empty(assistant.Canceled);
    }

    private static void AssertHandedOff(Arranged arranged, string reason)
    {
        var host = arranged.Host;
        var contact = host.Context.Contact;
        Assert.Equal((WhatsAppConversationMode.Manual, true, reason), (contact.Mode, contact.NeedsPerson, contact.HandoffReasonCode));
        AssertBlocked(arranged, null);
        Assert.Empty(host.Sessions.Rows);
        var outgoing = Assert.Single(host.Conversation.Outgoing);
        Assert.Equal(arranged.RequestId, outgoing.RequestId);
        Assert.Equal(WhatsAppOutgoingMessageState.Pending, outgoing.State);
        Assert.Equal(WhatsAppOutgoingMessageKind.Text, outgoing.Kind);
        Assert.True(outgoing.IsAssistantHandoff);
        Assert.Equal("Te paso con una persona del equipo.", outgoing.Body);
        Assert.Empty(outgoing.QuickReplies);
        var why = WhatsAppAssistantReplyRecordCodec.Parse(outgoing.AssistantReplyJson)!;
        Assert.Equal((WhatsAppAssistantActionKind.Handoff, reason), (why.Kind, why.HandoffReasonCode));
        AssertNoMoreWork(arranged, canceled: true);
    }
}
