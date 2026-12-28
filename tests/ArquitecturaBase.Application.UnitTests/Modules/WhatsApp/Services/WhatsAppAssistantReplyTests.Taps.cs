using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

public sealed partial class WhatsAppAssistantReplyTests
{
    [Theory]
    [InlineData(true, HandoffMessage)]
    [InlineData(false, LimitReached)]
    public async Task A_tap_on_a_fixed_text_button_over_the_daily_limit_goes_to_a_person(bool handoff, string expected)
    {
        var arranged = await QuestionSentAsync();
        var host = arranged.Host;
        var contact = host.Context.Contact;
        if (!handoff) arranged.Agents.Agent = Without(WhatsAppAssistantActionKind.Handoff);
        arranged.History.Replies = 10;
        var tap = Tap(arranged, 1);
        host.Assistant.ResetCalls();

        var work = await arranged.Dispatch.PrepareAsync(contact.Id, Ct);

        Assert.True(work.IsSuccess);
        Assert.Null(work.Value);
        Assert.NotNull(tap.AssistantProcessedAtUtc);
        Assert.Equal((handoff ? WhatsAppConversationMode.Manual : WhatsAppConversationMode.Assistant, handoff, handoff ? "dailyReplyLimit" : null),
            (contact.Mode, contact.NeedsPerson, contact.HandoffReasonCode));
        var reply = Assert.Single(host.Requests.Rows, row => row.SourceMessageId == tap.Id);
        var outgoing = Assert.Single(host.Conversation.Outgoing, message => message.RequestId != arranged.RequestId);
        Assert.Equal((WhatsAppAssistantRequestState.Sent, (Guid?)outgoing.Id), (reply.State, reply.OutgoingId));
        Assert.Equal((expected, handoff, WhatsAppOutgoingMessageKind.Text), (outgoing.Body, outgoing.IsAssistantHandoff, outgoing.Kind));
        Assert.Empty(outgoing.QuickReplies);
        Assert.Equal([arranged.RequestId, reply.RequestId], host.Conversation.Outgoing.Select(message => message.RequestId));
        Assert.Equal((0, 0), (host.Assistant.Gets, host.Assistant.Submits));
        Assert.Empty(host.Assistant.Canceled);
    }

    [Fact]
    public async Task A_case_button_is_answered_before_recovering_a_form_choice()
    {
        var arranged = await QuestionSentAsync();
        var host = arranged.Host;
        var contact = host.Context.Contact;
        var now = host.Context.Clock.GetUtcNow().UtcDateTime;
        var original = host.Reader.Source! with { Id = Guid.NewGuid(), Body = "Quiero cargar una visita" };
        var question = WhatsAppAssistantRequest.Create(Guid.NewGuid(), contact.Id, original.Id, contact.UserId!.Value,
            contact.UserId.Value, WhatsAppAssistantRequestKind.Automatic, contact.ModeRevision, contact.LinkRevision,
            Assert.Single(host.Requests.Rows).ContextJson!, now, original.ContentExpiresAtUtc);
        Assert.True(question.Ready(Guid.NewGuid(), null, now));
        Assert.True(question.AttachQuestion(Guid.NewGuid(), now));
        host.Requests.Add(question);
        host.Reader.PinnedSource = original;
        host.Reader.Choice = new(Guid.NewGuid(), "wamid.fictitious-choice",
            WhatsAppAssistantReplyCodec.Encode(question.RequestId, Guid.NewGuid(), Guid.NewGuid()), now);
        var tap = Tap(arranged, 1);

        var first = await arranged.Dispatch.PrepareAsync(contact.Id, Ct);

        Assert.True(first.IsSuccess);
        Assert.Null(first.Value);
        Assert.NotNull(tap.AssistantProcessedAtUtc);
        var reply = Assert.Single(host.Requests.Rows, row => row.SourceMessageId == tap.Id);
        Assert.Equal("Te esperamos de 9 a 18.", Assert.Single(host.Conversation.Outgoing, row => row.Id == reply.OutgoingId).Body);
        Assert.Equal(WhatsAppAssistantRequestState.Ready, question.State);

        host.Reader.CaseTap = null;
        var second = await arranged.Dispatch.PrepareAsync(contact.Id, Ct);

        Assert.True(second.IsSuccess);
        Assert.NotNull(second.Value);
        Assert.Equal(question.RequestId, second.Value.RequestId);
        Assert.False(second.Value.ShouldSubmit);
        Assert.Equal(2, host.Conversation.Outgoing.Count);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("relinked")]
    [InlineData("repeated")]
    public async Task A_tap_that_is_not_of_a_current_question_is_only_marked(string reason)
    {
        var arranged = await QuestionSentAsync();
        var host = arranged.Host;
        var contact = host.Context.Contact;
        var question = Assert.Single(host.Requests.Rows);
        var tap = Tap(arranged, 1, reason == "unknown" ? WhatsAppAssistantCaseButtonCodec.Encode(Guid.NewGuid(), 1) : null);
        var now = host.Context.Clock.GetUtcNow().UtcDateTime;
        if (reason == "relinked")
        {
            contact.UnlinkUser();
            contact.LinkUser(question.SubjectUserId);
        }
        if (reason == "repeated")
        {
            var prior = WhatsAppAssistantRequest.Create(Guid.NewGuid(), contact.Id, tap.Id, question.SubjectUserId, question.SubjectUserId,
                WhatsAppAssistantRequestKind.Automatic, contact.ModeRevision, contact.LinkRevision, question.ContextJson!, now, now.AddDays(1));
            Assert.True(prior.FinishWithoutReply(false, now));
            host.Requests.Add(prior);
        }
        var before = host.Requests.Rows.Select(row => (row.RequestId, row.State)).ToArray();
        host.Assistant.ResetCalls();

        var work = await arranged.Dispatch.PrepareAsync(contact.Id, Ct);

        Assert.True(work.IsSuccess);
        Assert.Null(work.Value);
        Assert.Equal(now, tap.AssistantProcessedAtUtc);
        Assert.Equal(before, host.Requests.Rows.Select(row => (row.RequestId, row.State)));
        Assert.Equal(question.OutgoingId, Assert.Single(host.Conversation.Outgoing).Id);
        Assert.Equal((WhatsAppConversationMode.Assistant, false), (contact.Mode, contact.NeedsPerson));
        Assert.Equal((0, 0), (host.Assistant.Gets, host.Assistant.Submits));
        Assert.Empty(host.Assistant.Canceled);
    }

    [Fact]
    public async Task A_tap_on_a_case_button_is_answered_before_a_request_that_was_waiting()
    {
        var arranged = await QuestionSentAsync();
        var host = arranged.Host;
        var contact = host.Context.Contact;
        var previous = Guid.NewGuid();
        host.Reader.ChangeRequest = previous;
        host.Reader.Source = host.Reader.Source! with
        {
            Id = Guid.NewGuid(), Body = "¿Cuándo abren?", OccurredAtUtc = host.Context.Clock.GetUtcNow().UtcDateTime
        };
        host.Context.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstQuiet);
        var pending = (await arranged.Dispatch.PrepareAsync(contact.Id, Ct)).Value!;
        var waiting = Assert.Single(host.Requests.Rows, row => row.RequestId == pending.RequestId);
        var tap = Tap(arranged, 1);
        host.Reader.Source = host.Reader.Source with
        {
            Id = tap.Id, Kind = tap.Kind, Body = tap.Body!, WaMessageId = tap.WaMessageId, ReplyId = tap.ReplyId, OccurredAtUtc = tap.OccurredAtUtc
        };

        var first = await arranged.Dispatch.PrepareAsync(contact.Id, Ct);

        Assert.True(first.IsSuccess);
        Assert.Null(first.Value);
        Assert.NotNull(tap.AssistantProcessedAtUtc);
        Assert.Equal(WhatsAppAssistantRequestState.Pending, waiting.State);
        Assert.Empty(host.Assistant.Canceled);
        var reply = Assert.Single(host.Requests.Rows, row => row.SourceMessageId == tap.Id);
        var outgoing = Assert.Single(host.Conversation.Outgoing, message => message.RequestId != arranged.RequestId);
        Assert.Equal((WhatsAppAssistantRequestState.Sent, (Guid?)outgoing.Id), (reply.State, reply.OutgoingId));
        Assert.Equal(("Te esperamos de 9 a 18.", "Horario"), (outgoing.Body, Record(outgoing).Button));
        Assert.Empty(outgoing.QuickReplies);

        // The reader no longer offers a marked tap, but it is still the latest message.
        host.Reader.CaseTap = null;
        host.Reader.Source = host.Reader.Source with { AssistantProcessedAtUtc = tap.AssistantProcessedAtUtc };
        var second = await arranged.Dispatch.PrepareAsync(contact.Id, Ct);

        Assert.True(second.IsSuccess);
        Assert.Null(second.Value);
        Assert.Equal((WhatsAppAssistantRequestState.Blocked, (Guid?)previous), (waiting.State, waiting.ChangeRequestId));
        Assert.Equal(waiting.RequestId, Assert.Single(host.Assistant.Canceled).RequestId);
        host.Reader.References[waiting.RequestId] = WhatsAppAssistantSuggestionPolicy.Reference(waiting);
        Assert.True((await CompleteManyAsync(arranged with { RequestId = waiting.RequestId }, (ReplyV2, ExactHours))).IsSuccess);
        Assert.Null(waiting.OutgoingId);
        Assert.Equal([arranged.RequestId, waiting.RequestId, reply.RequestId], host.Requests.Rows.Select(row => row.RequestId));
        Assert.Equal([arranged.RequestId, reply.RequestId], host.Conversation.Outgoing.Select(message => message.RequestId));
    }
}
