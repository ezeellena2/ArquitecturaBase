using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

// AB-365, the adversarial review: the capture repeated with what was sealed, a confirmation that keeps failing, a spent summary, the
// type of a file in another version, two rounds at once, the turn before a tap, the real round of the contact, ids that are not of
// the conversation, loads that ended, a person who takes the conversation while confirming, the retention by conversation, an owner
// that cannot take it now, the expiry by the tap's time, the access of step 1 and the load's language.
public sealed partial class WhatsAppConversationalLoadIntegrationTests
{
    // HIGH 1: the owner answers a receipt it saved before reading any file, so a retry whose copy the retention removed meanwhile
    // sends the same sealed file, without its bytes, and gets the same number.
    [Fact]
    public async Task A_retry_after_the_owner_saved_answers_the_same_number_and_origin_though_the_copy_went()
    {
        var sink = new ConversationalLoadRecordSink { FailAfterSaveOnce = true };
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var field = Guid.NewGuid();
        var photo = await PhotoAsync(host, contact, host.Clock.GetUtcNow().UtcDateTime.AddDays(-90).AddHours(1));
        var load = await SeedLoadAsync(host, contact, [new(field, 0, photo, "photo")]);
        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);

        await Assert.ThrowsAsync<InvalidOperationException>(() => ProcessAsync(host, contact));
        Assert.Equal(WhatsAppConversationalLoadState.Confirming, (await LoadAsync(host, load.Id)).State);
        host.Clock.Advance(TimeSpan.FromHours(2));
        await ProcessAsync(host, contact);

        Assert.Equal(2, sink.Captures.Count);
        var (first, retry) = (Assert.Single(sink.Captures[0].Files!), Assert.Single(sink.Captures[1].Files!));
        Assert.Equal(new byte[] { 1, 2, 3 }, first.Content);
        Assert.Null(retry.Content);
        Assert.Equal((first.FieldId, first.Position, first.SourceId, first.Type, first.Name, first.ContentType, first.Sha256),
            (retry.FieldId, retry.Position, retry.SourceId, retry.Type, retry.Name, retry.ContentType, retry.Sha256));
        var saved = await LoadAsync(host, load.Id);
        Assert.Equal((WhatsAppConversationalLoadState.Confirmed, 41L), (saved.State, saved.RecordNumber!.Value));
        Assert.Equal(Saved(41), await ReplyAsync(host, contact, confirm));
        Assert.Equal(load.ReceiptId, Assert.Single(await OriginsAsync(host, host.ReadOnlyOperator, load.ReceiptId)).SourceReceiptId);
    }

    // MEDIUM 2: five failures and fifteen minutes since the first, the window of a file that keeps failing: the load pauses with its
    // values and its receipt, and the conversation goes to a person, who can discard it.
    [Fact]
    public async Task A_confirmation_that_keeps_failing_gives_up_to_a_person_after_fifteen_minutes()
    {
        var sink = new ConversationalLoadRecordSink { Failures = 6 };
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);

        for (var failure = 0; failure < 5; failure++) await Assert.ThrowsAsync<InvalidOperationException>(() => ProcessAsync(host, contact));
        Assert.Equal(WhatsAppConversationalLoadState.Confirming, (await LoadAsync(host, load.Id)).State);
        host.Clock.Advance(TimeSpan.FromMinutes(15));
        await ProcessAsync(host, contact);

        Assert.Equal(6, sink.Captures.Count);
        var paused = await LoadAsync(host, load.Id);
        Assert.Equal((WhatsAppConversationalLoadState.Paused, WhatsAppConversationalLoadErrors.ConfirmFailed.Code, load.ReceiptId, false, true),
            (paused.State, paused.ReasonCode, paused.ReceiptId, paused.ReceiptSpent, paused.ReceiptUncertain));
        Assert.Equal("Se rompió la persiana", paused.Values["motivo"]);
        var row = await ContactRowAsync(host, contact);
        Assert.Equal((WhatsAppConversationMode.Manual, WhatsAppConversationalLoadPolicy.ConfirmFailedHandoff), (row.Mode, row.HandoffReasonCode));
        Assert.True(await MarkedAsync(host, confirm));
        Assert.True((await DiscardAsync(host, host.FirstOperator, contact, paused, paused.Revision)).IsSuccess);
    }

    // The coordinator's review: giving up does not know whether the owner saved the receipt, so it keeps it. Back with the assistant,
    // «Confirmar» of the same summary repeats it, also after the load's time, and the owner answers the number it saved: no second response.
    [Fact]
    public async Task A_confirmation_that_gave_up_after_the_owner_saved_answers_the_same_number_without_another_response()
    {
        var sink = new ConversationalLoadRecordSink { FailAfterSaveOnce = true };
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ProcessAsync(host, contact));
        sink.Failures = 4;
        for (var failure = 0; failure < 3; failure++) await Assert.ThrowsAsync<InvalidOperationException>(() => ProcessAsync(host, contact));
        host.Clock.Advance(TimeSpan.FromMinutes(15));
        await ProcessAsync(host, contact);
        var paused = await LoadAsync(host, load.Id);
        Assert.Equal((WhatsAppConversationalLoadState.Paused, true), (paused.State, paused.ReceiptUncertain));

        host.Clock.Advance(TimeSpan.FromHours(25));
        Assert.Empty(await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppConversationalLoadMaintenanceService>().ListExpiredAsync(Ct)));
        Assert.True(await SetModeAsync(host, contact, paused, WhatsAppConversationMode.Assistant));
        var again = await TapAsync(host, contact, paused, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        Assert.Equal(6, sink.Captures.Count);
        Assert.All(sink.Captures, capture => Assert.Equal(load.ReceiptId, capture.SourceReceiptId));
        var saved = await LoadAsync(host, load.Id);
        Assert.Equal((WhatsAppConversationalLoadState.Confirmed, 41L), (saved.State, saved.RecordNumber!.Value));
        Assert.Equal(Saved(41), await ReplyAsync(host, contact, again));
    }

    // MEDIUM 2: after a restart, the scan of the contacts finds a load left «confirmando» even when its tap is no longer one to attend.
    [Fact]
    public async Task The_scan_finds_a_load_left_confirming_and_the_round_repeats_its_capture()
    {
        var sink = new ConversationalLoadRecordSink { FailOnce = true };
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        var processor = host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>();

        Assert.Equal(WhatsAppInboundRoundOutcome.Failed, await processor.RunContactAsync(contact.ContactId, Ct));
        host.Clock.Advance(TimeSpan.FromHours(25));

        Assert.Equal([contact.ContactId], await processor.ListPendingContactsAsync([], Ct));
        Assert.Equal(WhatsAppInboundRoundOutcome.Done, await processor.RunContactAsync(contact.ContactId, Ct));
        Assert.Equal(2, sink.Captures.Count);
        Assert.Equal(WhatsAppConversationalLoadState.Confirmed, (await LoadAsync(host, load.Id)).State);
        Assert.True(await MarkedAsync(host, confirm));
        Assert.Empty(await processor.ListPendingContactsAsync([], Ct));
    }

    // MEDIUM 3: a summary whose receipt was refused is shown again as another revision, with the same values and another receipt.
    [Fact]
    public async Task A_refused_summary_shown_again_is_another_revision_whose_receipt_saves()
    {
        var sink = new ConversationalLoadRecordSink();
        sink.Next.Enqueue(new("Rejected", null, null, "Forms.Record.AuthorizationChanged"));
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        var reissued = await host.InTransactionAsync(async services =>
        {
            var row = await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppConversationalLoad>().SingleAsync(item => item.Id == load.Id, Ct);
            Assert.True(row.Reissue(host.Clock.GetUtcNow().UtcDateTime, 24).IsSuccess);
            return row;
        }, Ct);
        var confirm = await TapAsync(host, contact, reissued, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        Assert.Equal((load.Revision + 1, false), (reissued.Revision, reissued.ReceiptSpent));
        Assert.Equal([load.ReceiptId, reissued.ReceiptId], sink.Captures.Select(capture => capture.SourceReceiptId));
        Assert.NotEqual(load.ReceiptId, reissued.ReceiptId);
        Assert.Equal("Se rompió la persiana", sink.Captures[1].Answers["motivo"]);
        Assert.Equal(Saved(41), await ReplyAsync(host, contact, confirm));
    }

    // MEDIUM 4: a file that follows into the version conversed now takes the type of its question there.
    [Fact]
    public async Task A_file_that_follows_into_another_version_takes_the_type_of_its_question_there()
    {
        var sink = new ConversationalLoadRecordSink();
        var next = Guid.NewGuid();
        var field = Guid.NewGuid();
        sink.Next.Enqueue(new("Rejected", null, null, WhatsAppConversationalLoadService.ConversationUnavailableCode));
        sink.Move = new(next, new Dictionary<string, string> { ["motivo"] = "Se rompió la persiana" }, new Dictionary<Guid, string> { [field] = "document" });
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var photo = await PhotoAsync(host, contact, host.Clock.GetUtcNow().UtcDateTime.AddMinutes(-5));
        var load = await SeedLoadAsync(host, contact, [new(field, 0, photo, "photo")]);

        await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);
        var moved = await LoadAsync(host, load.Id);
        await TapAsync(host, contact, moved, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        Assert.Equal(new WhatsAppConversationalLoadFile(field, 0, photo, "document"), Assert.Single(moved.Files));
        Assert.Equal((next, "document"), (sink.Captures[1].VersionId, Assert.Single(sink.Captures[1].Files!).Type));
    }

    // MEDIUM 5: a round that finds the load «confirmando» by the very tap it attends leaves it to the round that confirms.
    [Fact]
    public async Task A_second_round_leaves_the_tap_its_load_is_confirming_unmarked_and_unanswered()
    {
        var sink = new ConversationalLoadRecordSink { FailOnce = true };
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ProcessAsync(host, contact));

        var tap = await ChoiceAsync(host, confirm);
        var attended = await host.ScopeAsync(services =>
            services.GetRequiredService<IWhatsAppConversationalLoadStateService>().AttendTapAsync(contact.ContactId, tap, Ct));

        Assert.Equal(WhatsAppConversationalLoadTapResponse.InFlight, attended.Value);
        Assert.False(await MarkedAsync(host, confirm));
        Assert.Null(await ReferenceAsync(host, contact, confirm));
        Assert.Equal(WhatsAppConversationalLoadState.Confirming, (await LoadAsync(host, load.Id)).State);
    }

    // MEDIUM 6 and «text, then Confirmar»: a tap waits for the turn before it and never replaces it; what that turn changes, the tap sees.
    [Fact]
    public async Task A_tap_waits_for_the_turn_before_it_and_never_replaces_it()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        await host.AddNewerSourceAsync(contact, Ct);
        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);

        Assert.Null(await PendingTapAsync(host, contact));
        await ProcessAsync(host, contact);
        Assert.Empty(sink.Captures);
        var work = await host.ScopeAsync(async services => (await services.GetRequiredService<IWhatsAppAssistantDispatchService>().PrepareAsync(contact.ContactId, Ct)).Value);
        Assert.Equal("Un pedido posterior.", work!.Operation!.Text);
        Assert.Null(await PendingTapAsync(host, contact));
        await host.CompleteAsync(contact, work.RequestId, "no-reply", Ct);

        Assert.Equal(WhatsAppAssistantRequestState.NoReply, await host.ScopeAsync(services =>
            services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>().AsNoTracking()
                .Where(row => row.RequestId == work.RequestId).Select(row => row.State).SingleAsync(Ct)));
        Assert.Equal(confirm, (await PendingTapAsync(host, contact))?.Id);
        await ProcessAsync(host, contact);
        Assert.Single(sink.Captures);
        Assert.Equal(Saved(41), await ReplyAsync(host, contact, confirm));
    }

    // MEDIUM 7, AB-350: the real round of the contact, with the real load service: a creation tap before the load's goes first.
    [Fact]
    public async Task The_round_attends_an_earlier_creation_tap_before_the_load_tap_and_then_saves()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        var authoring = await RawTapAsync(host, contact, WhatsAppAssistantAuthoringReplyCodec.Encode(Guid.NewGuid(), Guid.NewGuid(),
            WhatsAppAssistantAuthoringReplyCodec.Create));
        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        var processor = host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>();

        Assert.Null(await PendingTapAsync(host, contact));
        Assert.Equal([contact.ContactId], await processor.ListPendingContactsAsync([], Ct));
        Assert.Equal(WhatsAppInboundRoundOutcome.Done, await processor.RunContactAsync(contact.ContactId, Ct));

        Assert.True(await MarkedAsync(host, authoring) && await MarkedAsync(host, confirm));
        Assert.Equal(WhatsAppConversationalLoadState.Confirmed, (await LoadAsync(host, load.Id)).State);
        Assert.Equal(Saved(41), await ReplyAsync(host, contact, confirm));
        Assert.Empty(await processor.ListPendingContactsAsync([], Ct));
    }

    // MEDIUM 7: the real round saves first and interprets the text that followed «Confirmar» after, in the same round.
    [Fact]
    public async Task The_round_saves_before_interpreting_a_text_that_followed_confirm()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        host.Operations.AllowSubmit = true;
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await host.AddNewerSourceAsync(contact, Ct);

        Assert.Equal(WhatsAppInboundRoundOutcome.Done,
            await host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().RunContactAsync(contact.ContactId, Ct));

        Assert.Equal(WhatsAppConversationalLoadState.Confirmed, (await LoadAsync(host, load.Id)).State);
        Assert.Equal(Saved(41), await ReplyAsync(host, contact, confirm));
        Assert.Equal("Un pedido posterior.", Assert.Single(host.Operations.SubmitRequests).Text);
    }

    // MEDIUM 7 and LOW 12: an id that is not of a summary of this conversation, or of its latest revision, saves nothing.
    [Fact]
    public async Task Forged_malformed_foreign_and_future_ids_save_nothing_and_say_the_summary_changed()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var other = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        var foreign = await SeedLoadAsync(host, other);
        Guid[] taps =
        [
            await RawTapAsync(host, contact, WhatsAppConversationalLoadReplyCodec.Prefix + "no-es-una-carga"),
            await RawTapAsync(host, contact, WhatsAppConversationalLoadReplyCodec.Encode(Guid.NewGuid(), load.Revision, WhatsAppConversationalLoadReplyCodec.Confirm)),
            await RawTapAsync(host, contact, WhatsAppConversationalLoadReplyCodec.Encode(foreign.Id, foreign.Revision, WhatsAppConversationalLoadReplyCodec.Confirm)),
            await RawTapAsync(host, contact, WhatsAppConversationalLoadReplyCodec.Encode(load.Id, load.Revision + 1, WhatsAppConversationalLoadReplyCodec.Confirm)),
        ];

        await ProcessAsync(host, contact);

        Assert.Empty(sink.Captures);
        foreach (var tap in taps)
        {
            Assert.Equal(Replaced, await ReplyAsync(host, contact, tap));
            Assert.True(await MarkedAsync(host, tap));
        }
        Assert.Equal(WhatsAppConversationalLoadState.InProgress, (await LoadAsync(host, load.Id)).State);
        Assert.Equal(WhatsAppConversationalLoadState.InProgress, (await LoadAsync(host, foreign.Id)).State);
    }

    // MEDIUM 7 and LOW 11: a load that ended answers how it ended, whatever button of it the person taps.
    [Fact]
    public async Task A_tap_on_a_load_that_ended_says_how_it_ended()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var confirmed = await SeedLoadAsync(host, contact);
        await TapAsync(host, contact, confirmed, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);
        var discarded = await SeedLoadAsync(host, contact);
        await SetModeAsync(host, contact, discarded, WhatsAppConversationMode.Manual);
        Assert.True((await DiscardAsync(host, host.FirstOperator, contact, discarded, discarded.Revision)).IsSuccess);
        await SetModeAsync(host, contact, discarded, WhatsAppConversationMode.Assistant);
        var expired = await SeedLoadAsync(host, contact);
        host.Clock.Advance(TimeSpan.FromHours(25));
        Assert.True((await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppConversationalLoadMaintenanceService>()
            .ExpireAsync(contact.ContactId, Ct))).Value);

        var afterSaving = await TapAsync(host, contact, confirmed, WhatsAppConversationalLoadReplyCodec.Change);
        var afterDiscard = await TapAsync(host, contact, discarded, WhatsAppConversationalLoadReplyCodec.Confirm);
        var afterExpiry = await TapAsync(host, contact, expired, WhatsAppConversationalLoadReplyCodec.Cancel);
        await ProcessAsync(host, contact);

        Assert.Single(sink.Captures);
        Assert.Equal(Saved(41), await ReplyAsync(host, contact, afterSaving));
        Assert.Equal("Listo: cancelé la carga y no guardé nada.", await ReplyAsync(host, contact, afterDiscard));
        Assert.Equal("Esa carga venció: pasaron 24 horas sin cambios y no guardé nada.", await ReplyAsync(host, contact, afterExpiry));
    }

    // MEDIUM 7, CC-D9: a person who takes the conversation while confirming lets the owner answer; then the load pauses for them, and
    // the tap is not answered. Discarding waits for that pause.
    [Fact]
    public async Task Taking_the_conversation_while_confirming_waits_for_the_owner_and_then_pauses_the_load()
    {
        var sink = new ConversationalLoadRecordSink { FailOnce = true };
        sink.Next.Enqueue(new("Rejected", null, null, "Forms.Record.AuthorizationChanged"));
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ProcessAsync(host, contact));

        Assert.False(await SetModeAsync(host, contact, load, WhatsAppConversationMode.Manual));
        Assert.Equal(WhatsAppConversationalLoadErrors.NotPaused, (await DiscardAsync(host, host.FirstOperator, contact, load, load.Revision)).Error);
        await ProcessAsync(host, contact);

        var paused = await LoadAsync(host, load.Id);
        Assert.Equal((WhatsAppConversationalLoadState.Paused, "Forms.Record.AuthorizationChanged"), (paused.State, paused.ReasonCode));
        Assert.True(await MarkedAsync(host, confirm));
        Assert.Null(await ReferenceAsync(host, contact, confirm));
        Assert.True((await DiscardAsync(host, host.FirstOperator, contact, paused, paused.Revision)).IsSuccess);
    }

    // MEDIUM 7, AB-350: a tap keeps its turn for a day; one that a later message left behind longer is not attended any more.
    [Fact]
    public async Task A_tap_left_behind_more_than_a_day_is_not_attended()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        host.Clock.Advance(TimeSpan.FromHours(25));
        await host.AddNewerSourceAsync(contact, Ct);

        Assert.Null(await PendingTapAsync(host, contact));
        await ProcessAsync(host, contact);

        Assert.Empty(sink.Captures);
        Assert.False(await MarkedAsync(host, confirm));
        Assert.Null(await ReferenceAsync(host, contact, confirm));
    }

    // MEDIUM 7 and LOW 13, CC-D8: the retention expires every load whose time ran out, more than a batch, one conversation per unit of work.
    [Fact]
    public async Task The_retention_expires_more_loads_than_a_batch_one_conversation_at_a_time()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var count = WhatsAppConversationalLoadMaintenanceService.ExpiryBatchSize + 1;
        var loads = await host.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var now = host.Clock.GetUtcNow().UtcDateTime;
            var ids = new List<Guid>();
            for (var index = 0; index < count; index++)
            {
                var contact = WhatsAppContact.Create(MetaWebhook.UniqueWaId(), MetaWebhook.UniqueBsuid(), "Persona ficticia", now);
                var load = WhatsAppConversationalLoad.Start(contact.Id, DefinitionId, VersionId, Guid.NewGuid(), contact.LinkRevision, "es", now, 24);
                Assert.True(load.Propose(new Dictionary<string, string> { ["motivo"] = "Se rompió la persiana" }, [], now, 24).IsSuccess);
                db.AddRange(contact, load);
                ids.Add(load.Id);
            }
            return ids.ToArray();
        }, Ct);
        host.Clock.Advance(TimeSpan.FromHours(25));

        await host.Host.Services.GetRequiredService<WhatsAppMessageRetentionService>().ClearExpiredTextsAsync(Ct);

        Assert.Equal(count, await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Database.SqlQuery<int>(
            $"""SELECT COUNT(*)::int AS "Value" FROM "WhatsAppConversationalLoads" WHERE "Id" = ANY({loads}) AND "State" = 'Expired' AND "ValuesJson" IS NULL""")
            .SingleAsync(Ct)));
    }

    // LOW 9: an owner that cannot take it now keeps nothing, says so, and the same summary can try again with the same receipt.
    [Fact]
    public async Task An_owner_that_cannot_take_it_now_saves_nothing_and_the_same_summary_tries_again()
    {
        var sink = new ConversationalLoadRecordSink();
        sink.Next.Enqueue(new("Unavailable", null, null, null));
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);

        var first = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);
        var back = await LoadAsync(host, load.Id);
        var again = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        Assert.Equal("No pude guardar la respuesta ahora. Probá de nuevo en un rato.", await ReplyAsync(host, contact, first));
        Assert.Equal((WhatsAppConversationalLoadState.InProgress, load.Revision, load.ReceiptId, false, WhatsAppConversationalLoadErrors.OwnerUnavailable.Code),
            (back.State, back.Revision, back.ReceiptId, back.ReceiptSpent, back.ReasonCode));
        Assert.All(sink.Captures, capture => Assert.Equal(load.ReceiptId, capture.SourceReceiptId));
        Assert.Equal(Saved(41), await ReplyAsync(host, contact, again));
    }

    // LOW 8, CC-D8: the load's time is checked by when the tap arrived, not by when the round attends it.
    [Fact]
    public async Task A_confirm_that_arrived_in_time_saves_though_it_is_attended_after_the_expiry()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        host.Clock.Advance(TimeSpan.FromHours(23));
        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        host.Clock.Advance(TimeSpan.FromHours(2));

        await ProcessAsync(host, contact);

        Assert.Equal(WhatsAppConversationalLoadState.Confirmed, (await LoadAsync(host, load.Id)).State);
        Assert.Equal(Saved(41), await ReplyAsync(host, contact, confirm));
    }

    // LOW 14, rule 4: step 1 checks the access the load started with; an account that is no longer active saves nothing.
    [Fact]
    public async Task Confirm_of_an_account_that_is_no_longer_active_saves_nothing()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        await host.InTransactionAsync(async services =>
        {
            await services.GetRequiredService<IUserRepository>().SetActiveAsync(contact.RecipientId, false, Ct);
            return true;
        }, Ct);

        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        Assert.Empty(sink.Captures);
        Assert.True(await MarkedAsync(host, confirm));
        Assert.Equal(WhatsAppConversationalLoadState.InProgress, (await LoadAsync(host, load.Id)).State);
    }

    // LOW 15: the replies go in the load's language, which is the conversation's when it started.
    [Fact]
    public async Task The_replies_go_in_the_language_of_the_load()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact, culture: "en");

        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        Assert.Equal("en", Assert.Single(sink.Captures).PresentationCulture);
        Assert.Equal("Done: I saved your response with number 41.", await ReplyAsync(host, contact, confirm));
    }

    private static Task<WhatsAppAssistantChoiceRow?> PendingTapAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact) =>
        host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantReader>().FindPendingConversationalLoadTapAsync(contact.ContactId, Ct));

    private static Task<WhatsAppAssistantChoiceRow> ChoiceAsync(WhatsAppAssistantScenario host, Guid tapId) => host.ScopeAsync(services =>
        services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().AsNoTracking().Where(item => item.Id == tapId)
            .Select(item => new WhatsAppAssistantChoiceRow(item.Id, item.WaMessageId, item.ReplyId!, item.OccurredAtUtc)).SingleAsync(Ct));

    private static Task<WhatsAppContact> ContactRowAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact) => host.ScopeAsync(services =>
        services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().AsNoTracking().SingleAsync(item => item.Id == contact.ContactId, Ct));
}
