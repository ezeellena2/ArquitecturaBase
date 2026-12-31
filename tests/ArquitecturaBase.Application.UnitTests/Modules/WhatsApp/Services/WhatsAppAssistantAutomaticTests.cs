using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

public sealed partial class WhatsAppAssistantAutomaticTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static WhatsAppAssistantDispatchService Service(WhatsAppAssistantSuggestionFixture host) =>
        WhatsAppAssistantTurnFixture.Create(host);

    private static async Task<WhatsAppAssistantSuggestionFixture> HostAsync(bool withReference = true, string recipientCulture = "es")
    {
        var host = await WhatsAppAssistantSuggestionFixture.ReadyAsync(recipientCulture);
        host.Requests.Rows.Clear();
        host.Context.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        var captured = await host.Context.Policy.CaptureAsync(host.Context.Contact,null,Ct);
        Assert.True(captured.IsSuccess);
        if (withReference)
        {
            var source = host.Reader.Source!;
            var row = WhatsAppAssistantRequest.Create(host.Request.RequestId,host.Context.Contact.Id,source.Id,
                host.Context.Subject.Id,host.Context.Subject.Id,WhatsAppAssistantRequestKind.Automatic,
                host.Context.Contact.ModeRevision,host.Context.Contact.LinkRevision,
                JsonSerializer.Serialize(captured.Value.Context,JsonSerializerOptions.Web),source.OccurredAtUtc,source.ContentExpiresAtUtc);
            host.Requests.Add(row);
            host.Reader.Reference = WhatsAppAssistantSuggestionPolicy.Reference(row);
        }
        else host.Reader.Reference = null;
        host.Assistant.Outcome = host.Assistant.Outcome.Value with { Provenance = host.Assistant.Outcome.Value.Provenance! with { ChannelId = "whatsapp-assistant" } };
        return host;
    }

    [Fact]
    public async Task A_missing_contact_has_no_work()
    {
        var host = await HostAsync(withReference: false);
        host.Assistant.ResetCalls();

        var result = await Service(host).PrepareAsync(Guid.NewGuid(), Ct);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
        Assert.Empty(host.Requests.Rows);
        Assert.Empty(host.Conversation.Outgoing);
        Assert.Empty(host.Sessions.Rows);
        Assert.Empty(host.Assistant.Canceled);
        Assert.Equal((0, 0), (host.Assistant.Submits, host.Assistant.Gets));
    }

    [Fact]
    public async Task A_message_in_manual_attention_with_nothing_waiting_prepares_nothing()
    {
        var host = new WhatsAppAssistantSuggestionFixture();
        var contact = host.Context.Contact;
        Assert.Equal(WhatsAppConversationMode.Manual, contact.Mode);
        var source = host.Reader.Source!;
        var message = WhatsAppMessage.Inbound(contact.Id, "wamid.fictitious-manual", WhatsAppMessageKind.Text, source.Body, null, source.OccurredAtUtc);
        host.Messages.Messages.Add(message);
        host.Reader.Source = source with { Id = message.Id, WaMessageId = message.WaMessageId };

        var result = await Service(host).PrepareAsync(contact.Id, Ct);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
        Assert.Null(message.AssistantProcessedAtUtc);
        Assert.Empty(host.Requests.Rows);
        Assert.Empty(host.Conversation.Outgoing);
        Assert.Empty(host.Sessions.Rows);
        Assert.Empty(host.Assistant.Canceled);
        Assert.Equal((0, 0), (host.Assistant.Submits, host.Assistant.Gets));
    }

    [Fact]
    public async Task Automatic_preparation_captures_the_linked_subject_without_an_operator_or_home_permission()
    {
        var host = await HostAsync(false);
        var result = await Service(host).PrepareAsync(host.Context.Contact.Id,Ct);
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(host.Context.Subject.Id,result.Value.Operation!.Context.ActorUserId);
        Assert.Equal(host.Context.Subject.Id,result.Value.Operation!.Context.SubjectUserId);
        Assert.Equal("whatsapp-assistant",result.Value.Operation!.Context.ChannelId);
        Assert.Equal(15,result.Value.Operation!.Context.AllowedCapabilities.Count);
        Assert.DoesNotContain(result.Value.Operation.Context.AllowedCapabilities, capability => capability.Id is "forms.suggestion-candidates" or "forms.propose-suggestion");
        Assert.Empty(result.Value.Operation!.Context.RequiredPermissions.Actor);
        Assert.Empty(result.Value.Operation!.Context.RequiredPermissions.Subject);
        Assert.Equal(host.Reader.Source!.Body,result.Value.Operation!.Text);
        Assert.Single(host.Requests.Rows);
    }

    [Fact]
    public async Task Preparing_a_conversation_again_preserves_the_uuid_and_interpretation_after_the_offer_quota_is_exhausted()
    {
        var host = await HostAsync(false);
        var service = Service(host);
        var first = await service.PrepareAsync(host.Context.Contact.Id,Ct);
        host.Reader.OfferCount = 2;
        var second = await service.PrepareAsync(host.Context.Contact.Id,Ct);
        Assert.NotNull(first.Value); Assert.NotNull(second.Value);
        Assert.Equal(first.Value.RequestId,second.Value.RequestId);
        Assert.False(first.Value.RecoverOnly); Assert.False(second.Value.RecoverOnly);
        Assert.Single(host.Requests.Rows);
    }

    [Fact]
    public async Task Only_a_pending_turn_that_lost_its_personal_query_is_limited_to_recovery()
    {
        var host = await HostAsync(withReference: false);
        var context = host.Context;
        context.Agents.Agent = host.Agents.Agent = Agent(dailyOffers: 2);
        context.Sources.Add(new FakePersonalReadSource());
        context.Permissions.Permissions[context.Subject.Id] = ["reports.read"];
        context.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstQuiet);
        var service = Service(host);
        var first = (await service.PrepareAsync(context.Contact.Id, Ct)).Value!;
        Assert.Contains(AssistantReadProposal.Reference, first.Operation!.Context.AllowedCapabilities);
        Assert.False(first.RecoverOnly);
        Assert.False((await service.PrepareAsync(context.Contact.Id, Ct)).Value!.RecoverOnly);

        context.Permissions.Permissions[context.Subject.Id] = [];
        var recovered = (await service.PrepareAsync(context.Contact.Id, Ct)).Value!;

        Assert.True(recovered.RecoverOnly);
        Assert.Equal(first.RequestId, recovered.RequestId);
        Assert.Equal(first.Operation.Context.AllowedCapabilities, recovered.Operation!.Context.AllowedCapabilities);
        Assert.Null(recovered.TypingMessageId);
        Assert.Equal(first.RequestId, Assert.Single(host.Requests.Rows).RequestId);
        Assert.Empty(host.Assistant.Canceled);
    }

    [Fact]
    public async Task A_transient_acceptance_failure_keeps_the_reference_pending_for_retry()
    {
        var host = await HostAsync();
        var transient = WhatsAppAssistantErrors.Unavailable with { Metadata = new Dictionary<string, object?> { ["retryable"] = true } };
        var completed = await Service(host).CompleteAsync(host.Context.Contact.Id, host.Request.RequestId, transient, Ct);
        Assert.True(completed.IsSuccess);
        Assert.Equal(WhatsAppAssistantRequestState.Pending, host.Requests.Rows[0].State);
        var retry = await Service(host).PrepareAsync(host.Context.Contact.Id, Ct);
        Assert.NotNull(retry.Value);
        Assert.Equal(host.Request.RequestId, retry.Value.RequestId);
        Assert.Empty(host.Conversation.Outgoing);
    }

    [Fact]
    public async Task Automatic_registration_uses_the_existing_session_and_outbox_with_explicit_assistant_origin()
    {
        var host = await HostAsync();
        Assert.True((await Service(host).CompleteAsync(host.Context.Contact.Id,host.Request.RequestId,host.Assistant.Outcome,Ct)).IsSuccess);
        var outgoing = Assert.Single(host.Conversation.Outgoing);
        var session = Assert.Single(host.Sessions.Rows);
        Assert.Equal(WhatsAppMessageOrigin.Assistant,outgoing.Origin);
        Assert.Null(outgoing.OperatorUserId); Assert.Null(session.OperatorUserId);
        Assert.Equal(host.Context.Subject.Id,outgoing.RecipientUserId);
        Assert.Equal(host.Context.Contact.ModeRevision,outgoing.AssistantModeRevision);
        Assert.Equal(WhatsAppMessageOrigin.Assistant,session.Origin);
        Assert.Equal(WhatsAppAssistantRequestState.Sent,host.Requests.Rows[0].State);
        Assert.Equal(host.Forms.Prefill.Value.Fields.Select(field=>field.FieldId),host.Protector.Content!.Origin.IncludedFieldIds);
        Assert.Equal("whatsapp-assistant",host.Protector.Content.Origin.Proposal!.Provenance.ChannelId);
        Assert.Equal(0,host.Assistant.Submits);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Quota_or_prior_decline_prevents_the_offer_after_discovery_without_recording_a_missing_form(bool declined)
    {
        var host = await HostAsync(); host.Reader.OfferCount = declined ? 0 : 2; host.Reader.Declined = declined;
        Assert.True((await Service(host).CompleteAsync(host.Context.Contact.Id,host.Request.RequestId,host.Assistant.Outcome,Ct)).IsSuccess);
        Assert.Equal(WhatsAppAssistantRequestState.Blocked,host.Requests.Rows[0].State);
        Assert.Empty(host.Conversation.Outgoing); Assert.Empty(host.Sessions.Rows);
        Assert.True(host.Forms.Previews > 0);
    }

    [Fact]
    public async Task A_new_source_cancels_only_the_superseded_operation_outside_the_channel_transaction()
    {
        var host = await HostAsync();
        var original = host.Reader.Reference!;
        host.Reader.Source = host.Reader.Source! with { Id = Guid.NewGuid() };
        var prepared = await Service(host).PrepareAsync(host.Context.Contact.Id, Ct);
        Assert.True(prepared.IsSuccess);
        Assert.Null(prepared.Value);
        var canceled = Assert.Single(host.Assistant.Canceled);
        Assert.Equal(original.RequestId, canceled.RequestId);
        Assert.Equal(JsonSerializer.Serialize(WhatsAppAssistantSuggestionPolicy.Context(original)), JsonSerializer.Serialize(canceled.Context));
        Assert.Equal(WhatsAppAssistantRequestState.Blocked, host.Requests.Rows[0].State);
        var next = await Service(host).PrepareAsync(host.Context.Contact.Id, Ct);
        Assert.NotNull(next.Value);
        Assert.NotEqual(original.RequestId, next.Value.RequestId);
        Assert.Single(host.Assistant.Canceled);
    }

    [Fact]
    public async Task A_new_audio_without_a_transcript_cancels_the_old_text_interpretation()
    {
        var host = await HostAsync();
        var original = host.Reader.Reference!;
        host.Reader.Source = null;
        var prepared = await Service(host).PrepareAsync(host.Context.Contact.Id, Ct);
        Assert.True(prepared.IsSuccess);
        Assert.Null(prepared.Value);
        Assert.Equal(original.RequestId, Assert.Single(host.Assistant.Canceled).RequestId);
        Assert.Equal(WhatsAppAssistantRequestState.Blocked, host.Requests.Rows[0].State);
        Assert.Empty(host.Conversation.Outgoing);
    }

    [Fact]
    public async Task A_manual_takeover_while_the_model_is_running_prevents_the_automatic_effect()
    {
        var host = await HostAsync(); host.Context.Contact.ChangeMode(WhatsAppConversationMode.Manual, null, DateTime.UnixEpoch);
        Assert.True((await Service(host).CompleteAsync(host.Context.Contact.Id,host.Request.RequestId,host.Assistant.Outcome,Ct)).IsSuccess);
        Assert.Equal(WhatsAppAssistantRequestState.Blocked,host.Requests.Rows[0].State);
        Assert.Empty(host.Conversation.Outgoing);
    }

    [Theory]
    [InlineData("es", "en")]
    [InlineData("en", "es")]
    public async Task A_recipient_language_change_blocks_automatic_acceptance_of_the_old_proposal(string original, string current)
    {
        var host = await HostAsync(recipientCulture: original);
        var service = Service(host);
        var prepared = await service.PrepareAsync(host.Context.Contact.Id, Ct);
        Assert.True(prepared.IsSuccess);
        Assert.NotNull(prepared.Value);
        Assert.Equal(original, prepared.Value.Operation!.Context.Culture);
        var modeRevision = host.Context.Contact.ModeRevision;
        var linkRevision = host.Context.Contact.LinkRevision;
        var submits = host.Assistant.Submits;
        var account = await host.Context.Users.FindByIdAsync(host.Context.Subject.Id, Ct);
        Assert.NotNull(account);
        Assert.Equal(original, account.Culture);
        await host.Context.Users.ArrangeAsync(users => users.UpdateProfileAsync(account.Id, account.DisplayName, current, account.TimeZoneId, Ct));

        var result = await service.CompleteAsync(host.Context.Contact.Id, host.Request.RequestId, host.Assistant.Outcome, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(WhatsAppAssistantRequestState.Blocked, Assert.Single(host.Requests.Rows).State);
        Assert.Equal(modeRevision, host.Context.Contact.ModeRevision);
        Assert.Equal(linkRevision, host.Context.Contact.LinkRevision);
        Assert.Empty(host.Sessions.Rows);
        Assert.Empty(host.Conversation.Outgoing);
        Assert.Equal(submits, host.Assistant.Submits);
    }
    [Fact]
    public async Task A_newer_business_receipt_prevents_sending_the_old_interpretation()
    {
        var host = await HostAsync(); host.Reader.Source = host.Reader.Source! with { Id = Guid.NewGuid() };
        Assert.True((await Service(host).CompleteAsync(host.Context.Contact.Id,host.Request.RequestId,host.Assistant.Outcome,Ct)).IsSuccess);
        Assert.Equal(WhatsAppAssistantRequestState.Blocked,host.Requests.Rows[0].State);
        Assert.Empty(host.Conversation.Outgoing);
        Assert.Equal(host.Request.RequestId, Assert.Single(host.Assistant.Canceled).RequestId);
    }

    [Fact]
    public async Task No_reply_stays_silent_even_when_the_offer_quota_is_already_exhausted()
    {
        var host = await HostAsync(); host.Reader.OfferCount = 2;
        var proposal = new AssistantObservedProposal(Guid.NewGuid(),Guid.NewGuid(),new("whatsapp.no-reply",1),new WhatsAppAssistantNoReplyPayload("not_form"),
            AssistantCapabilityRole.None);
        var before = host.Context.Contact.LastInboundAtUtc;
        Assert.True((await Service(host).CompleteAsync(host.Context.Contact.Id,host.Request.RequestId,host.Assistant.Outcome.Value with { Proposal = proposal },Ct)).IsSuccess);
        Assert.Equal(WhatsAppAssistantRequestState.NoReply,host.Requests.Rows[0].State);
        Assert.Equal(before,host.Context.Contact.LastInboundAtUtc); Assert.Empty(host.Conversation.Outgoing);
    }

    [Fact]
    public async Task A_completion_replay_does_not_consume_another_slot_or_repeat_a_confirmed_offer()
    {
        var host = await HostAsync(); var service = Service(host);
        Assert.True((await service.CompleteAsync(host.Context.Contact.Id,host.Request.RequestId,host.Assistant.Outcome,Ct)).IsSuccess);
        host.Reader.OfferCount = 2;
        Assert.True((await service.CompleteAsync(host.Context.Contact.Id,host.Request.RequestId,host.Assistant.Outcome,Ct)).IsSuccess);
        Assert.Single(host.Conversation.Outgoing); Assert.Single(host.Sessions.Rows);
    }

    [Fact]
    public async Task Current_owner_rejection_at_acceptance_discards_the_earlier_preview()
    {
        var host = await HostAsync(); host.Forms.ForSendingPrefill = FlowErrors.StateConflict;
        Assert.True((await Service(host).CompleteAsync(host.Context.Contact.Id,host.Request.RequestId,host.Assistant.Outcome,Ct)).IsSuccess);
        Assert.Equal(WhatsAppAssistantRequestState.Blocked,host.Requests.Rows[0].State);
        Assert.Empty(host.Conversation.Outgoing); Assert.Empty(host.Sessions.Rows);
    }
    [Theory]
    [InlineData(4,5,4)]
    [InlineData(5,6,3)]
    public async Task Offer_day_boundaries_skip_a_midnight_that_does_not_exist(int day,int nextDay,int endHourUtc)
    {
        var host=await HostAsync();host.Context.Clock.SetUtcNow(new DateTimeOffset(2027,9,day,12,0,0,TimeSpan.Zero));
        var context=WhatsAppAssistantSuggestionPolicy.Context(host.Reader.Reference!) with {TimeZoneId="America/Santiago"};
        Assert.True(TimeZoneInfo.FindSystemTimeZoneById(context.TimeZoneId).IsInvalidTime(new DateTime(2027,9,5)));
        Assert.True(await WhatsAppAssistantAcceptanceFixture.CreateCapacity(host).HasOfferCapacityAsync(host.Context.Contact.Id,context,Ct));
        var count=Assert.IsType<(DateTime FromUtc,DateTime ToUtc,Guid? ExcludingRequestId)>(host.Reader.LastCount);
        Assert.Equal(new DateTime(2027,9,day,4,0,0,DateTimeKind.Utc),count.FromUtc);
        Assert.Equal(new DateTime(2027,9,nextDay,endHourUtc,0,0,DateTimeKind.Utc),count.ToUtc);
    }
    [Fact]
    public async Task The_offer_day_uses_the_captured_business_timezone_instead_of_the_operator_timezone()
    {
        var host=await HostAsync();
        Assert.True((await Service(host).CompleteAsync(host.Context.Contact.Id,host.Request.RequestId,host.Assistant.Outcome,Ct)).IsSuccess);
        var count=Assert.IsType<(DateTime FromUtc,DateTime ToUtc,Guid? ExcludingRequestId)>(host.Reader.LastCount);
        Assert.Equal(new DateTime(2026,10,17,4,0,0,DateTimeKind.Utc),count.FromUtc);
        Assert.Equal(new DateTime(2026,10,18,4,0,0,DateTimeKind.Utc),count.ToUtc);
        Assert.Equal(host.Request.RequestId,count.ExcludingRequestId);
    }
    [Fact]
    public async Task An_earlier_automatic_send_without_a_result_prevents_a_second_automatic_enqueue()
    {
        var host=await HostAsync();host.Reader.HasUnresolvedOffer=true;
        Assert.True((await Service(host).CompleteAsync(host.Context.Contact.Id,host.Request.RequestId,host.Assistant.Outcome,Ct)).IsSuccess);
        Assert.Equal(WhatsAppAssistantRequestState.Blocked,host.Requests.Rows[0].State);
        Assert.Empty(host.Conversation.Outgoing);
    }
    [Fact]
    public async Task A_manual_send_without_a_result_also_prevents_a_new_automatic_enqueue()
    {
        var host=await HostAsync();host.Conversation.Unresolved=true;
        Assert.True((await Service(host).CompleteAsync(host.Context.Contact.Id,host.Request.RequestId,host.Assistant.Outcome,Ct)).IsSuccess);
        Assert.Equal(WhatsAppAssistantRequestState.Blocked,host.Requests.Rows[0].State);
        Assert.Empty(host.Conversation.Outgoing);
    }
}
