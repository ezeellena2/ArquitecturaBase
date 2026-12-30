using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;
public sealed class WhatsAppAssistantClarificationTests
{
    private static CancellationToken Ct=>TestContext.Current.CancellationToken;
    private static WhatsAppAssistantDispatchService Service(WhatsAppAssistantSuggestionFixture host) =>
        WhatsAppAssistantTurnFixture.Create(host);
    private static async Task<(WhatsAppAssistantSuggestionFixture Host,Guid RequestId)> HostAsync()
    {
        var host=await WhatsAppAssistantSuggestionFixture.ReadyAsync();host.Requests.Rows.Clear();host.Reader.Reference=null;
        host.Context.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        var work=await Service(host).PrepareAsync(host.Context.Contact.Id,Ct);Assert.NotNull(work.Value);
        var proposal=host.Assistant.Outcome.Value.Proposal! with {Capability=new("forms.clarify-registration",1), Role = AssistantCapabilityRole.Clarification};
        host.Assistant.Outcome=host.Assistant.Outcome.Value with {RequestId=work.Value.RequestId,Proposal=proposal,
            Provenance=host.Assistant.Outcome.Value.Provenance! with {ChannelId="whatsapp-assistant"}};
        var form=host.Forms.Prefill.Value.Form;
        host.Forms.Clarification=new StructuredFormClarificationResponse("¿Qué formulario querés completar?",
            [new(form.DefinitionId,form.VersionId,"Visita",4),new(Guid.NewGuid(),Guid.NewGuid(),"Compra",5)]);
        return(host,work.Value.RequestId);
    }
    private static void Choose(WhatsAppAssistantSuggestionFixture host,Guid requestId,StructuredFormClarificationChoice choice, string? replyId = null)
    {
        var message=WhatsAppMessage.Inbound(host.Context.Contact.Id,"wamid.fictitious-choice-"+Guid.NewGuid().ToString("N"),WhatsAppMessageKind.ButtonReply,
            choice.Label,replyId ?? WhatsAppAssistantReplyCodec.Encode(requestId,choice.DefinitionId,choice.VersionId),host.Context.Clock.GetUtcNow().UtcDateTime);
        message.Classify(WhatsAppMessagePurpose.Business);
        message.MarkProcessed(host.Context.Clock.GetUtcNow().UtcDateTime);
        message.SetInboundSequence(2 + host.Messages.Messages.Count);
        host.Messages.Messages.Add(message);
        host.Reader.Choice=new(message.Id,message.WaMessageId,message.ReplyId!,message.OccurredAtUtc);
        host.Reader.PinnedSource ??= host.Reader.Source;
        host.Reader.Source = null;
        host.Forms.Clarification=host.Forms.Clarification.Value with {SelectedForm=host.Forms.Prefill.Value with {Fields=[],Reason="Eligió este formulario entre las opciones ofrecidas."}};
    }

    [Fact]
    public async Task A_choice_is_consumed_without_an_engine_failure_reply_when_the_operation_can_no_longer_be_read()
    {
        var (host, id) = await HostAsync();
        var service = Service(host);
        var contact = host.Context.Contact;
        Assert.True((await service.CompleteAsync(contact.Id, id, host.Assistant.Outcome, Ct)).IsSuccess);
        var question = Assert.Single(host.Conversation.Outgoing);
        Choose(host, id, host.Forms.Clarification.Value.Choices[0]);
        var recovery = (await service.PrepareAsync(contact.Id, Ct)).Value!;
        Assert.Equal(id, recovery.RequestId);
        Assert.False(recovery.ShouldSubmit);
        // The question already went out. Recovering its operation can still fail the engine's permission check.
        host.Assistant.Outcome = Error.Forbidden("Ai.Assistant.ContentBlocked", "Fictitious loss of read access.");
        var failed = await host.Assistant.GetAsync(recovery.Operation!.Context, id, Ct);

        var result = await service.CompleteAsync(contact.Id, id, failed, Ct);

        Assert.True(result.IsSuccess);
        Assert.NotNull(Assert.Single(host.Messages.Messages).AssistantProcessedAtUtc);
        var row = Assert.Single(host.Requests.Rows);
        Assert.Equal(WhatsAppAssistantRequestState.Blocked, row.State);
        Assert.Null(row.OutgoingId);
        Assert.Equal(question.Id, Assert.Single(host.Conversation.Outgoing).Id);
        Assert.Empty(host.Sessions.Rows);
        Assert.Equal((WhatsAppConversationMode.Assistant, false), (contact.Mode, contact.NeedsPerson));
        Assert.Equal(id, Assert.Single(host.Assistant.Canceled).RequestId);
        Assert.Equal(0, host.Assistant.Submits);
    }

    [Fact]
    public async Task A_choice_replaced_by_a_newer_one_changes_nothing()
    {
        var (host, id) = await HostAsync();
        var service = Service(host);
        var contactId = host.Context.Contact.Id;
        Assert.True((await service.CompleteAsync(contactId, id, host.Assistant.Outcome, Ct)).IsSuccess);
        var choices = host.Forms.Clarification.Value.Choices;
        Choose(host, id, choices[0]);
        host.Reader.AfterNextChoiceRead = () => Choose(host, id, choices[1]);
        host.Assistant.ResetCalls();
        var commits = host.UnitOfWork.Commits;

        var result = await service.CompleteAsync(contactId, id, host.Assistant.Outcome, Ct);

        Assert.True(result.IsSuccess);
        AssertQuestionStillOpen(host, id);
        Assert.Equal(commits + 1, host.UnitOfWork.Commits);
        Assert.Equal(["Visita", "Compra"], host.Messages.Messages.Select(message => message.Body));
        Assert.Equal(host.Messages.Messages[1].Id, host.Reader.Choice!.Id);
    }

    [Fact]
    public async Task A_choice_followed_by_another_message_changes_nothing()
    {
        var (host, id) = await HostAsync();
        var service = Service(host);
        var contactId = host.Context.Contact.Id;
        Assert.True((await service.CompleteAsync(contactId, id, host.Assistant.Outcome, Ct)).IsSuccess);
        Choose(host, id, host.Forms.Clarification.Value.Choices[0]);
        host.Assistant.ResetCalls();
        var recovery = (await service.PrepareAsync(contactId, Ct)).Value!;
        Assert.Equal(id, recovery.RequestId);
        Assert.False(recovery.ShouldSubmit);

        var now = host.Context.Clock.GetUtcNow().UtcDateTime;
        var text = WhatsAppMessage.Inbound(contactId, "wamid.fictitious-followup", WhatsAppMessageKind.Text, "Otra consulta", null, now);
        text.Classify(WhatsAppMessagePurpose.Business);
        text.MarkProcessed(now);
        text.SetInboundSequence(3);
        host.Messages.Messages.Add(text);
        host.Reader.Source = new(text.Id, contactId, text.Body!, now, now.AddDays(90)) { WaMessageId = text.WaMessageId };
        // Only the latest business message can be a choice. The earlier tap is still unmarked.
        host.Reader.Choice = null;
        var transactions = host.UnitOfWork.Transactions;

        var result = await service.CompleteAsync(contactId, recovery.RequestId, host.Assistant.Outcome, Ct);

        Assert.True(result.IsSuccess);
        AssertQuestionStillOpen(host, id);
        Assert.Equal(["Visita", "Otra consulta"], host.Messages.Messages.Select(message => message.Body));
        Assert.Equal(transactions, host.UnitOfWork.Transactions);
    }

    private static void AssertQuestionStillOpen(WhatsAppAssistantSuggestionFixture host, Guid id)
    {
        var row = Assert.Single(host.Requests.Rows);
        Assert.Equal((id, WhatsAppAssistantRequestState.Ready), (row.RequestId, row.State));
        Assert.Null(row.DefinitionId);
        Assert.Null(row.OutgoingId);
        var question = Assert.Single(host.Conversation.Outgoing);
        Assert.Equal(question.Id, row.QuestionOutgoingId);
        Assert.Equal(WhatsAppOutgoingMessageKind.QuickReplies, question.Kind);
        Assert.Equal("¿Qué formulario querés completar?", question.Body);
        Assert.Equal(["Visita", "Compra"], question.QuickReplies.Select(button => button.Title));
        Assert.Equal(host.Forms.Clarification.Value.Choices.Select(choice => $"FORM_ASSISTANT:{id:N}:{choice.DefinitionId:N}:{choice.VersionId:N}"),
            question.QuickReplies.Select(button => button.Id));
        Assert.All(host.Messages.Messages, message => Assert.Null(message.AssistantProcessedAtUtc));
        Assert.Empty(host.Sessions.Rows);
        Assert.Null(host.Conversation.Load);
        Assert.Equal((0, 0), (host.Assistant.Gets, host.Assistant.Submits));
        Assert.Empty(host.Assistant.Canceled);
    }

    [Theory]
    [InlineData("closed")]
    [InlineData("malformed")]
    [InlineData("manual")]
    [InlineData("anotherContact")]
    public async Task A_choice_that_is_no_longer_valid_is_marked_without_asking_the_model(string reason)
    {
        var (host, id) = await HostAsync();
        var service = Service(host);
        var contact = host.Context.Contact;
        Assert.True((await service.CompleteAsync(contact.Id, id, host.Assistant.Outcome, Ct)).IsSuccess);
        var question = Assert.Single(host.Requests.Rows);
        var now = host.Context.Clock.GetUtcNow().UtcDateTime;
        if (reason == "closed") Assert.True(question.FinishWithoutReply(true, now));
        if (reason == "manual") contact.ChangeMode(WhatsAppConversationMode.Manual, null, now);
        var choice = host.Forms.Clarification.Value.Choices[0];
        if (reason == "anotherContact")
        {
            var (other, otherId) = await HostAsync();
            Assert.True((await Service(other).CompleteAsync(other.Context.Contact.Id, otherId, other.Assistant.Outcome, Ct)).IsSuccess);
            host.Requests.Add(Assert.Single(other.Requests.Rows));
            id = otherId;
            choice = other.Forms.Clarification.Value.Choices[0];
        }
        Choose(host, id, choice, reason == "malformed" ? "FORM_ASSISTANT:broken" : null);
        var before = host.Requests.Rows.Select(row => (row.RequestId, row.State)).ToArray();
        host.Assistant.ResetCalls();

        var result = await service.PrepareAsync(contact.Id, Ct);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
        Assert.Equal(now, Assert.Single(host.Messages.Messages).AssistantProcessedAtUtc);
        Assert.Equal(before, host.Requests.Rows.Select(row => (row.RequestId, row.State)));
        Assert.Equal(question.QuestionOutgoingId, Assert.Single(host.Conversation.Outgoing).Id);
        Assert.Empty(host.Sessions.Rows);
        Assert.Equal((0, 0), (host.Assistant.Gets, host.Assistant.Submits));
        Assert.Empty(host.Assistant.Canceled);
    }

    [Fact]
    public async Task A_choice_is_recovered_before_a_request_that_was_waiting()
    {
        var (host, id) = await HostAsync();
        var service = Service(host);
        var contactId = host.Context.Contact.Id;
        Assert.True((await service.CompleteAsync(contactId, id, host.Assistant.Outcome, Ct)).IsSuccess);
        var question = Assert.Single(host.Requests.Rows);
        var source = host.Reader.Source!;
        var previous = Guid.NewGuid();
        host.Reader.ChangeRequest = previous;
        host.Reader.Source = source with { Id = Guid.NewGuid(), Body = "Otra consulta" };
        var pending = (await service.PrepareAsync(contactId, Ct)).Value!;
        var waiting = Assert.Single(host.Requests.Rows, row => row.RequestId == pending.RequestId);
        host.Reader.Source = source;
        Choose(host, id, host.Forms.Clarification.Value.Choices[0]);
        var tap = Assert.Single(host.Messages.Messages);
        host.Assistant.ResetCalls();

        var first = await service.PrepareAsync(contactId, Ct);

        Assert.True(first.IsSuccess);
        Assert.NotNull(first.Value);
        Assert.False(first.Value.ShouldSubmit);
        Assert.Equal((id, source.Body), (first.Value.RequestId, first.Value.Operation!.Text));
        Assert.Equal(WhatsAppAssistantRequestState.Pending, waiting.State);
        Assert.Null(tap.AssistantProcessedAtUtc);
        Assert.Empty(host.Assistant.Canceled);
        var asked = Assert.Single(host.Conversation.Outgoing);
        Assert.Equal("¿Qué formulario querés completar?", asked.Body);
        Assert.Equal(["Visita", "Compra"], asked.QuickReplies.Select(button => button.Title));

        host.Reader.References[id] = WhatsAppAssistantSuggestionPolicy.Reference(question);
        Assert.True((await service.CompleteAsync(contactId, id, host.Assistant.Outcome, Ct)).IsSuccess);
        Assert.NotNull(tap.AssistantProcessedAtUtc);
        var flow = Assert.Single(host.Conversation.Outgoing, message => message.Kind == WhatsAppOutgoingMessageKind.Flow);
        Assert.Equal("Te preparé el formulario «Visita» para que lo completes.", flow.Body);
        Assert.Empty(flow.QuickReplies);
        Assert.Equal((WhatsAppAssistantRequestState.Sent, (Guid?)flow.Id), (question.State, question.OutgoingId));
        Assert.Equal(WhatsAppAssistantRequestState.Pending, waiting.State);

        host.Reader.Choice = null;
        var second = await service.PrepareAsync(contactId, Ct);

        Assert.True(second.IsSuccess);
        Assert.Null(second.Value);
        Assert.Equal((WhatsAppAssistantRequestState.Blocked, (Guid?)previous), (waiting.State, waiting.ChangeRequestId));
        Assert.Null(waiting.OutgoingId);
        Assert.Equal(waiting.RequestId, Assert.Single(host.Assistant.Canceled).RequestId);
        Assert.Equal([asked.Id, flow.Id], host.Conversation.Outgoing.Select(message => message.Id));
        Assert.Equal([question, waiting], host.Requests.Rows);
        Assert.Single(host.Sessions.Rows);
        Assert.Equal(0, host.Assistant.Submits);
    }

    [Fact]
    public async Task Ambiguity_enqueues_one_static_question_with_real_sealed_choices_and_definition_revisions()
    {
        var(host,id)=await HostAsync();Assert.True((await Service(host).CompleteAsync(host.Context.Contact.Id,id,host.Assistant.Outcome,Ct)).IsSuccess);
        var question=Assert.Single(host.Conversation.Outgoing);Assert.Equal(WhatsAppOutgoingMessageKind.QuickReplies,question.Kind);
        Assert.Equal(host.Forms.Clarification.Value.Question,question.Body);Assert.Equal(id,question.RequestId);
        Assert.Equal(2,question.QuickReplies.Count);Assert.Equal(WhatsAppAssistantRequestState.Ready,host.Requests.Rows[0].State);
        Assert.Equal(question.Id,host.Requests.Rows[0].QuestionOutgoingId);Assert.Null(host.Requests.Rows[0].DefinitionId);
        foreach(var reply in question.QuickReplies)
        {
            Assert.True(WhatsAppAssistantReplyCodec.TryParse(reply.Id,out var requestId,out var definitionId,out var versionId));Assert.Equal(id,requestId);
            var expected=Assert.Single(host.Forms.Clarification.Value.Choices,choice=>choice.DefinitionId==definitionId && choice.VersionId==versionId);
            Assert.Equal(expected.Label,reply.Title);Assert.Equal(expected.DefinitionRevision,reply.DefinitionRevision);
        }
        Assert.Empty(host.Sessions.Rows);
    }
    [Fact]
    public async Task Choosing_a_question_recovers_the_existing_result_without_accepting_another_model_operation()
    {
        var(host,id)=await HostAsync();await Service(host).CompleteAsync(host.Context.Contact.Id,id,host.Assistant.Outcome,Ct);
        Choose(host,id,host.Forms.Clarification.Value.Choices[0]);
        var prepared=await Service(host).PrepareAsync(host.Context.Contact.Id,Ct);Assert.NotNull(prepared.Value);
        Assert.Equal(id,prepared.Value.RequestId);Assert.False(prepared.Value.ShouldSubmit);Assert.Equal(0,host.Assistant.Submits);
    }
    [Fact]
    public async Task The_second_daily_question_and_its_chosen_flow_share_one_offer_and_distinct_durable_outgoing_ids()
    {
        var(host,id)=await HostAsync();host.Reader.OfferCount=1;var service=Service(host);
        await service.CompleteAsync(host.Context.Contact.Id,id,host.Assistant.Outcome,Ct);
        var question=Assert.Single(host.Conversation.Outgoing);host.Reader.OfferCount=2;host.Reader.ExcludedOfferCount=1;
        Choose(host,id,host.Forms.Clarification.Value.Choices[0]);
        Assert.True((await service.CompleteAsync(host.Context.Contact.Id,id,host.Assistant.Outcome,Ct)).IsSuccess);
        var flow=Assert.Single(host.Conversation.Outgoing,item=>item.Kind==WhatsAppOutgoingMessageKind.Flow);
        Assert.NotEqual(question.RequestId,flow.RequestId);Assert.Single(host.Sessions.Rows);
        Assert.Equal(WhatsAppAssistantRequestState.Sent,host.Requests.Rows[0].State);Assert.Equal(flow.Id,host.Requests.Rows[0].OutgoingId);
        Assert.Equal(id,host.Reader.LastCount!.Value.ExcludingRequestId);Assert.True(host.Forms.LastClarification!.ForSending);
        Assert.Equal("forms.clarify-registration",host.Protector.Content!.Origin.Proposal!.CapabilityId);
        Assert.True((await service.CompleteAsync(host.Context.Contact.Id,id,host.Assistant.Outcome,Ct)).IsSuccess);
        Assert.Equal(2,host.Conversation.Outgoing.Count);Assert.Single(host.Sessions.Rows);
    }
    // Review of O36 (2026-11-22): an option of a question already offered consumes no other offer (the question and the chosen form are
    // one), so the day's limit does not stop it, also after the limit went down or the day changed. Before, it handed off with the
    // question's request id, which the database refuses for a second assistant outgoing.
    [Fact]
    public async Task Choosing_an_offered_question_sends_its_flow_even_when_the_days_offers_are_full()
    {
        var(host,id)=await HostAsync();host.Reader.OfferCount=1;var service=Service(host);
        host.Agents.Agent=new WhatsAppAssistantAgentRow(1,"es",new WhatsAppAssistantProfile("Asistente","","","","",new("Te paso con una persona del equipo.",null)),[],
            WhatsAppAssistantAgentLimits.DefaultLimits);
        await service.CompleteAsync(host.Context.Contact.Id,id,host.Assistant.Outcome,Ct);
        Assert.Single(host.Conversation.Outgoing);
        host.Reader.OfferCount=2;host.Reader.ExcludedOfferCount=2;
        Choose(host,id,host.Forms.Clarification.Value.Choices[0]);
        Assert.True((await service.CompleteAsync(host.Context.Contact.Id,id,host.Assistant.Outcome,Ct)).IsSuccess);
        Assert.Single(host.Conversation.Outgoing,item=>item.Kind==WhatsAppOutgoingMessageKind.Flow);
        Assert.Equal(2,host.Conversation.Outgoing.Count);
        Assert.Equal((WhatsAppConversationMode.Assistant,(string?)null),(host.Context.Contact.Mode,host.Context.Contact.HandoffReasonCode));
        Assert.Equal(WhatsAppAssistantRequestState.Sent,host.Requests.Rows[0].State);
    }
    [Fact]
    public async Task An_exhausted_quota_or_declined_option_never_enqueues_a_question()
    {
        var(host,id)=await HostAsync();host.Reader.OfferCount=2;
        Assert.True((await Service(host).CompleteAsync(host.Context.Contact.Id,id,host.Assistant.Outcome,Ct)).IsSuccess);
        Assert.Equal(WhatsAppAssistantRequestState.Blocked,host.Requests.Rows[0].State);Assert.Empty(host.Conversation.Outgoing);
    }
    [Fact]
    public async Task A_wrong_choice_version_is_consumed_without_poisoning_a_later_valid_choice()
    {
        var(host,id)=await HostAsync();var service=Service(host);await service.CompleteAsync(host.Context.Contact.Id,id,host.Assistant.Outcome,Ct);
        var real=host.Forms.Clarification.Value.Choices[0];Choose(host,id,real with {VersionId=Guid.NewGuid()});
        await service.CompleteAsync(host.Context.Contact.Id,id,host.Assistant.Outcome,Ct);
        Assert.Equal(WhatsAppAssistantRequestState.Ready,host.Requests.Rows[0].State);Assert.Empty(host.Sessions.Rows);
        Assert.NotNull(host.Messages.Messages[0].AssistantProcessedAtUtc);
        Choose(host,id,real);await service.CompleteAsync(host.Context.Contact.Id,id,host.Assistant.Outcome,Ct);
        Assert.Single(host.Sessions.Rows);Assert.Equal(2,host.Conversation.Outgoing.Count);
    }
    [Fact]
    public async Task A_late_choice_after_taking_manual_attention_never_creates_a_flow()
    {
        var(host,id)=await HostAsync();var service=Service(host);await service.CompleteAsync(host.Context.Contact.Id,id,host.Assistant.Outcome,Ct);
        Choose(host,id,host.Forms.Clarification.Value.Choices[0]);host.Context.Contact.ChangeMode(WhatsAppConversationMode.Manual, null, DateTime.UnixEpoch);
        await service.CompleteAsync(host.Context.Contact.Id,id,host.Assistant.Outcome,Ct);
        Assert.Empty(host.Sessions.Rows);Assert.Single(host.Conversation.Outgoing);Assert.NotNull(host.Messages.Messages[0].AssistantProcessedAtUtc);
    }
    [Theory]
    [InlineData("Registrar mantenimiento","Registrar una visita")]
    [InlineData("Registrar mantenimiento preventivo","Registrar mantenimiento correctivo")]
    public async Task Long_form_names_remain_in_the_question_and_have_distinct_provider_sized_titles(string first,string second)
    {
        var(host,id)=await HostAsync();var choices=host.Forms.Clarification.Value.Choices;
        host.Forms.Clarification=host.Forms.Clarification.Value with {Choices=[choices[0] with {Label=first},choices[1] with {Label=second}]};
        await Service(host).CompleteAsync(host.Context.Contact.Id,id,host.Assistant.Outcome,Ct);
        var question=Assert.Single(host.Conversation.Outgoing);Assert.Contains(first,question.Body!,StringComparison.Ordinal);Assert.Contains(second,question.Body!,StringComparison.Ordinal);
        Assert.All(question.QuickReplies,reply=>Assert.InRange(reply.Title.Length,1,20));Assert.Equal(2,question.QuickReplies.Select(reply=>reply.Title).Distinct(StringComparer.Ordinal).Count());
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_offered_choice_becomes_blocked_when_its_owner_withdraws_the_flow(bool onlyAtSending)
    {
        var(host,id)=await HostAsync();var service=Service(host);await service.CompleteAsync(host.Context.Contact.Id,id,host.Assistant.Outcome,Ct);
        Choose(host,id,host.Forms.Clarification.Value.Choices[0]);
        if(onlyAtSending)host.Forms.SendingClarification=FlowErrors.StateConflict;
        else host.Forms.Clarification=FlowErrors.StateConflict;
        await service.CompleteAsync(host.Context.Contact.Id,id,host.Assistant.Outcome,Ct);
        Assert.Equal(WhatsAppAssistantRequestState.Blocked,host.Requests.Rows[0].State);Assert.Empty(host.Sessions.Rows);Assert.Single(host.Conversation.Outgoing);
        Assert.NotNull(host.Messages.Messages[0].AssistantProcessedAtUtc);
        await service.CompleteAsync(host.Context.Contact.Id,id,host.Assistant.Outcome,Ct);Assert.Single(host.Conversation.Outgoing);
    }
}
