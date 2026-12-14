using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

// AB-338, E2 (WhatsApp's part) with PostgreSQL and a neutral owner of the captures: the load in course, confirming in steps, the
// order of the taps of its summary, the pause of Atención manual, the files the retention removed, another version and the expiry.
// The summaries are seeded (writing them is E4's): a revision of the load and its buttons, as the person taps them. The rounds, the
// failures and the ids of the adversarial review are in the .Rounds part.
[Collection(ApiTestGroup.Name)]
public sealed partial class WhatsAppConversationalLoadIntegrationTests(ApiFactory factory)
{
    private const string Replaced = "Ese resumen ya cambió. Usá los botones del último.";
    private static readonly Guid DefinitionId = Guid.Parse("0193a5c2-0000-7000-8000-0000000003a1");
    private static readonly Guid VersionId = Guid.Parse("0193a5c2-0000-7000-8000-0000000003a2");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Confirm_saves_once_with_the_receipt_answers_the_number_and_empties_the_values()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);

        var first = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);
        var second = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        var capture = Assert.Single(sink.Captures);
        Assert.Equal((load.ReceiptId, DefinitionId, VersionId, contact.RecipientId, "es", "Se rompió la persiana"),
            (capture.SourceReceiptId, capture.DefinitionId, capture.VersionId, capture.ActorUserId, capture.PresentationCulture, capture.Answers["motivo"]));
        var saved = await LoadAsync(host, load.Id);
        Assert.Equal((WhatsAppConversationalLoadState.Confirmed, 41L), (saved.State, saved.RecordNumber!.Value));
        Assert.Null(saved.ValuesJson);
        Assert.Null(saved.FilesJson);
        Assert.Equal(Saved(41), await ReplyAsync(host, contact, first));
        Assert.Equal(Saved(41), await ReplyAsync(host, contact, second));
        Assert.True(await MarkedAsync(host, first) && await MarkedAsync(host, second));
        Assert.Equal(0, await ColumnNullsAsync(host, load.Id));
    }

    // Rule 6: the origin of the response is the receipt of the confirmed load, through the channel's own source; the chat only for
    // whoever has «whatsapp.read» (not the person, here). A receipt that saved nothing is no origin.
    [Fact]
    public async Task The_origin_of_the_saved_response_is_the_chat_of_the_confirmed_load()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var saved = await SeedLoadAsync(host, contact);
        await TapAsync(host, contact, saved, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);
        var cancelled = await SeedLoadAsync(host, contact);
        await TapAsync(host, contact, cancelled, WhatsAppConversationalLoadReplyCodec.Cancel);
        await ProcessAsync(host, contact);

        var withChat = await OriginsAsync(host, host.ReadOnlyOperator, saved.ReceiptId, cancelled.ReceiptId);
        var withoutChat = await OriginsAsync(host, contact.RecipientId, saved.ReceiptId);

        var origin = Assert.Single(withChat);
        Assert.Equal((saved.ReceiptId, "phone", "Assistant", (Guid?)contact.ContactId), (origin.SourceReceiptId, origin.ChannelId, origin.SenderKind, origin.ConversationId));
        Assert.Null(origin.SenderUserId);
        Assert.NotNull(origin.MaskedAddress);
        var plain = Assert.Single(withoutChat);
        Assert.Equal((saved.ReceiptId, (Guid?)null), (plain.SourceReceiptId, plain.ConversationId));
    }

    [Fact]
    public async Task Cancel_saves_nothing_and_a_confirm_of_that_summary_says_it_was_cancelled()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);

        var cancel = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Cancel);
        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        Assert.Empty(sink.Captures);
        var cancelled = await LoadAsync(host, load.Id);
        Assert.Equal(WhatsAppConversationalLoadState.Cancelled, cancelled.State);
        Assert.Null(cancelled.ValuesJson);
        Assert.Equal("Listo: cancelé la carga y no guardé nada.", await ReplyAsync(host, contact, cancel));
        Assert.Equal("Listo: cancelé la carga y no guardé nada.", await ReplyAsync(host, contact, confirm));
    }

    // Rule 4: a confirmation already taken wins, and «Cambiar algo» before it leaves the same summary to confirm.
    [Fact]
    public async Task Change_asks_what_to_change_confirm_still_saves_and_cancel_after_it_answers_the_number()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);

        var change = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Change);
        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        var cancel = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Cancel);
        await ProcessAsync(host, contact);

        Assert.Single(sink.Captures);
        Assert.Equal("Decime qué querés cambiar, por escrito o con un audio.", await ReplyAsync(host, contact, change));
        Assert.Equal(Saved(41), await ReplyAsync(host, contact, confirm));
        Assert.Equal(Saved(41), await ReplyAsync(host, contact, cancel));
        Assert.Equal(WhatsAppConversationalLoadState.Confirmed, (await LoadAsync(host, load.Id)).State);
    }

    [Fact]
    public async Task A_confirm_followed_by_a_text_saves_first_and_the_text_is_a_new_message()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await host.AddNewerSourceAsync(contact, Ct);

        await ProcessAsync(host, contact);

        Assert.Single(sink.Captures);
        Assert.Equal(WhatsAppConversationalLoadState.Confirmed, (await LoadAsync(host, load.Id)).State);
        Assert.Equal(Saved(41), await ReplyAsync(host, contact, confirm));
        var work = await host.ScopeAsync(async services => (await services.GetRequiredService<IWhatsAppAssistantDispatchService>().PrepareAsync(contact.ContactId, Ct)).Value);
        Assert.Equal("Un pedido posterior.", work!.Operation!.Text);
    }

    [Fact]
    public async Task A_button_of_an_earlier_summary_says_it_changed_and_saves_nothing()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var old = await SeedLoadAsync(host, contact);
        await ProposeAgainAsync(host, old.Id);

        var tap = await TapAsync(host, contact, old, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        Assert.Empty(sink.Captures);
        Assert.Equal(Replaced, await ReplyAsync(host, contact, tap));
        Assert.Equal(WhatsAppConversationalLoadState.InProgress, (await LoadAsync(host, old.Id)).State);
    }

    [Fact]
    public async Task A_restart_while_confirming_repeats_the_capture_with_the_same_receipt_before_a_later_text()
    {
        var sink = new ConversationalLoadRecordSink { FailOnce = true };
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);

        await Assert.ThrowsAsync<InvalidOperationException>(() => ProcessAsync(host, contact));
        Assert.Equal(WhatsAppConversationalLoadState.Confirming, (await LoadAsync(host, load.Id)).State);
        Assert.False(await MarkedAsync(host, confirm));
        await host.AddNewerSourceAsync(contact, Ct);
        await ProcessAsync(host, contact);

        Assert.Equal(2, sink.Captures.Count);
        Assert.All(sink.Captures, capture => Assert.Equal(load.ReceiptId, capture.SourceReceiptId));
        Assert.Equal(WhatsAppConversationalLoadState.Confirmed, (await LoadAsync(host, load.Id)).State);
        Assert.Equal(Saved(41), await ReplyAsync(host, contact, confirm));
        Assert.True(await MarkedAsync(host, confirm));
    }

    [Fact]
    public async Task A_file_the_retention_removed_leaves_the_load_and_the_next_summary_confirms_the_rest()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var field = Guid.NewGuid();
        var gone = await PhotoAsync(host, contact, host.Clock.GetUtcNow().UtcDateTime.AddDays(-91));
        var kept = await PhotoAsync(host, contact, host.Clock.GetUtcNow().UtcDateTime.AddMinutes(-5));
        var load = await SeedLoadAsync(host, contact, [new(field, 0, gone, "photo"), new(field, 1, kept, "photo")]);

        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        Assert.Empty(sink.Captures);
        var reply = await ReplyAsync(host, contact, confirm);
        Assert.StartsWith("La foto de las ", reply);
        Assert.EndsWith(" ya no está guardada. Mandala de nuevo si la querés sumar.", reply);
        var left = await LoadAsync(host, load.Id);
        Assert.Equal((WhatsAppConversationalLoadState.InProgress, load.Revision + 1), (left.State, left.Revision));
        Assert.Equal(new WhatsAppConversationalLoadFile(field, 0, kept, "photo"), Assert.Single(left.Files));

        await TapAsync(host, contact, left, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);
        var file = Assert.Single(Assert.Single(sink.Captures).Files!);
        Assert.Equal((field, "image/jpeg", 3), (file.FieldId, file.ContentType, file.Content!.Length));
    }

    [Fact]
    public async Task Another_published_version_takes_the_load_with_what_follows()
    {
        var sink = new ConversationalLoadRecordSink();
        var next = Guid.NewGuid();
        sink.Next.Enqueue(new("Rejected", null, null, WhatsAppConversationalLoadService.ConversationUnavailableCode));
        sink.Move = new(next, new Dictionary<string, string> { ["motivo"] = "Se rompió la persiana" }, new Dictionary<Guid, string>());
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);

        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        var moved = await LoadAsync(host, load.Id);
        Assert.Equal((WhatsAppConversationalLoadState.InProgress, next, load.Revision + 1), (moved.State, moved.VersionId, moved.Revision));
        Assert.NotEqual(load.ReceiptId, moved.ReceiptId);
        Assert.Equal("Se rompió la persiana", moved.Values["motivo"]);
        Assert.Equal("El formulario se actualizó, así que todavía no guardé la respuesta. Revisá el resumen de nuevo antes de confirmar.",
            await ReplyAsync(host, contact, confirm));
    }

    [Fact]
    public async Task A_form_no_longer_conversed_saves_nothing_says_so_and_empties_the_values()
    {
        var sink = new ConversationalLoadRecordSink();
        sink.Next.Enqueue(new("Rejected", null, null, WhatsAppConversationalLoadService.ConversationUnavailableCode));
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);

        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        Assert.Equal(1, sink.MoveRequests);
        var ended = await LoadAsync(host, load.Id);
        Assert.Equal((WhatsAppConversationalLoadState.Cancelled, WhatsAppConversationalLoadService.ConversationUnavailableCode), (ended.State, ended.ReasonCode));
        Assert.Null(ended.ValuesJson);
        Assert.Equal("No guardé la respuesta: El formulario ya no se completa conversando así. La respuesta no se guardó.",
            await ReplyAsync(host, contact, confirm));
    }

    // Rule 1: the permission is the owner's to check when it captures; without it nothing is saved and the load goes on.
    [Fact]
    public async Task A_lost_permission_goes_back_in_course_with_its_reason()
    {
        var sink = new ConversationalLoadRecordSink();
        sink.Next.Enqueue(new("Rejected", null, null, "Forms.Record.AuthorizationChanged"));
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);

        await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        var back = await LoadAsync(host, load.Id);
        Assert.Equal((WhatsAppConversationalLoadState.InProgress, load.Revision, "Forms.Record.AuthorizationChanged", true),
            (back.State, back.Revision, back.ReasonCode, back.ReceiptSpent));
        Assert.Equal("Se rompió la persiana", back.Values["motivo"]);

        // The refused summary is spent: «Confirmar» again is an old button, and the owner is not asked again.
        var again = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);
        Assert.Single(sink.Captures);
        Assert.Equal(Replaced, await ReplyAsync(host, contact, again));
    }

    // Rule 5: another account never inherits the load.
    [Fact]
    public async Task A_changed_link_ends_the_load_without_saving()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        await host.InTransactionAsync(async services =>
        {
            var row = await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().SingleAsync(item => item.Id == contact.ContactId, Ct);
            row.UnlinkUser();
            row.LinkUser(contact.RecipientId);
            return row.LinkRevision;
        }, Ct);

        var tap = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        Assert.Empty(sink.Captures);
        var ended = await LoadAsync(host, load.Id);
        Assert.Equal((WhatsAppConversationalLoadState.Cancelled, WhatsAppConversationalLoadErrors.LinkChanged.Code), (ended.State, ended.ReasonCode));
        Assert.Null(ended.ValuesJson);
        Assert.True(await MarkedAsync(host, tap));
    }

    // CC-D8 and rule 2: the load answers only messages of the person, so it expires without writing; the notice names the sealed time.
    [Fact]
    public async Task An_expired_load_writes_nothing_until_the_person_taps_and_then_names_its_time()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        var outgoing = await OutgoingCountAsync(host, contact);
        host.Clock.Advance(TimeSpan.FromHours(25));

        var maintenance = (IServiceProvider services) => services.GetRequiredService<IWhatsAppConversationalLoadMaintenanceService>();
        Assert.Equal([contact.ContactId], await host.ScopeAsync(services => maintenance(services).ListExpiredAsync(Ct)));
        Assert.True((await host.ScopeAsync(services => maintenance(services).ExpireAsync(contact.ContactId, Ct))).Value);
        Assert.Empty(await host.ScopeAsync(services => maintenance(services).ListExpiredAsync(Ct)));
        Assert.Equal(outgoing, await OutgoingCountAsync(host, contact));
        var tap = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        var row = await LoadAsync(host, load.Id);
        Assert.Equal(WhatsAppConversationalLoadState.Expired, row.State);
        Assert.Null(row.ValuesJson);
        Assert.Empty(sink.Captures);
        Assert.Equal("Esa carga venció: pasaron 24 horas sin cambios y no guardé nada.", await ReplyAsync(host, contact, tap));
    }

    // CC-D9: with a person in charge the taps are only marked; back with the assistant, the latest summary goes on.
    [Fact]
    public async Task In_manual_attention_the_taps_are_only_marked_and_back_with_the_assistant_the_summary_confirms()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        await SetModeAsync(host, contact, load, WhatsAppConversationMode.Manual);

        var paused = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);
        Assert.Empty(sink.Captures);
        Assert.True(await MarkedAsync(host, paused));
        Assert.Null(await ReferenceAsync(host, contact, paused));
        Assert.Equal(WhatsAppConversationalLoadState.Paused, (await LoadAsync(host, load.Id)).State);

        await SetModeAsync(host, contact, load, WhatsAppConversationMode.Assistant);
        var back = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);
        Assert.Single(sink.Captures);
        Assert.Equal(Saved(41), await ReplyAsync(host, contact, back));
    }

    [Fact]
    public async Task An_operator_discards_only_a_paused_load_with_the_revision_they_saw()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);

        Assert.Equal(WhatsAppConversationalLoadErrors.NotPaused, (await DiscardAsync(host, host.FirstOperator, contact, load, load.Revision)).Error);
        await SetModeAsync(host, contact, load, WhatsAppConversationMode.Manual);
        Assert.Equal(WhatsAppChatErrors.Forbidden, (await DiscardAsync(host, host.ReadOnlyOperator, contact, load, load.Revision)).Error);
        Assert.Equal(WhatsAppConversationalLoadErrors.RevisionConflict, (await DiscardAsync(host, host.FirstOperator, contact, load, load.Revision - 1)).Error);
        Assert.True((await DiscardAsync(host, host.FirstOperator, contact, load, load.Revision)).IsSuccess);

        var discarded = await LoadAsync(host, load.Id);
        Assert.Equal((WhatsAppConversationalLoadState.Cancelled, (Guid?)host.FirstOperator), (discarded.State, discarded.CancelledByUserId));
        Assert.Null(discarded.ValuesJson);
    }

    // The copies of the chat in a private store in memory: the tests' own is off.
    private Task<WhatsAppAssistantScenario> CreateHostAsync(ConversationalLoadRecordSink sink) =>
        WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IStructuredRecordSink>(sink));
            services.RemoveAll<IPrivateFileStore>();
            services.AddSingleton<IPrivateFileStore>(new MemoryBrandFiles());
        }));

    private static Task<WhatsAppConversationalLoad> SeedLoadAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact,
        IReadOnlyList<WhatsAppConversationalLoadFile>? files = null, string culture = "es") => host.InTransactionAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var row = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contact.ContactId, Ct);
        var now = host.Clock.GetUtcNow().UtcDateTime;
        var load = WhatsAppConversationalLoad.Start(row.Id, DefinitionId, VersionId, contact.RecipientId, row.LinkRevision, culture, now, 24);
        Assert.True(load.Propose(new Dictionary<string, string> { ["motivo"] = "Se rompió la persiana" }, files ?? [], now, 24).IsSuccess);
        db.Add(load);
        // The summary answers what the person sent (a text, a photo), which its interpretation attended (E4): a tap waits for what
        // is still unattended before it.
        foreach (var message in await db.Set<WhatsAppMessage>().Where(item => item.ContactId == row.Id && item.Direction == WhatsAppMessageDirection.Inbound
            && item.Kind != WhatsAppMessageKind.ButtonReply && item.AssistantProcessedAtUtc == null).ToListAsync(Ct)) message.MarkAssistantProcessed(now);
        return load;
    }, Ct);

    // E4 writes the summaries: here, another revision of the same values.
    private static Task<long> ProposeAgainAsync(WhatsAppAssistantScenario host, Guid loadId) => host.InTransactionAsync(async services =>
    {
        var load = await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppConversationalLoad>().SingleAsync(item => item.Id == loadId, Ct);
        Assert.True(load.Propose(load.Values, load.Files, host.Clock.GetUtcNow().UtcDateTime, 24).IsSuccess);
        return load.Revision;
    }, Ct);

    private static Task<Guid> PhotoAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact, DateTime receivedAtUtc) =>
        host.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var row = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contact.ContactId, Ct);
            var photo = WhatsAppMessage.Inbound(row.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.ReceivedDocument, null, null, receivedAtUtc);
            Assert.True(photo.SetDocumentDescriptor("67890", "image/jpeg", new string('c', 64), null));
            var key = $"whatsapp/documents/{photo.Id:N}.jpg";
            Assert.True(photo.StoreDocument(key, 3, new string('d', 64), null, null).IsSuccess);
            photo.Classify(WhatsAppMessagePurpose.Business);
            photo.SetInboundSequence(row.RegisterInboundMessage());
            photo.MarkProcessed(receivedAtUtc);
            db.Add(photo);
            Assert.True(await services.GetRequiredService<IPrivateFileStore>().WriteOnceAsync(key, new MemoryStream([1, 2, 3]), "image/jpeg", Ct));
            return photo.Id;
        }, Ct);

    private static Task<Guid> TapAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact, WhatsAppConversationalLoad load, string action) =>
        RawTapAsync(host, contact, WhatsAppConversationalLoadReplyCodec.Encode(load.Id, load.Revision, action));

    private static Task<Guid> RawTapAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact, string replyId) =>
        host.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var row = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contact.ContactId, Ct);
            var now = host.Clock.GetUtcNow().UtcDateTime;
            var message = WhatsAppMessage.Inbound(row.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.ButtonReply, "Botón", replyId, now);
            message.Classify(WhatsAppMessagePurpose.Business);
            message.SetInboundSequence(row.RegisterInboundMessage());
            message.MarkProcessed(now);
            row.RecordInbound(row.WaId, row.UserIdentifier, row.ProfileName, now);
            db.Add(message);
            return message.Id;
        }, Ct);

    // As the round of the contact: one call per scope, until nothing is attended.
    private static async Task ProcessAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact)
    {
        for (var round = 0; round < 10; round++)
        {
            var attended = await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppConversationalLoadService>().ProcessTapAsync(contact.ContactId, Ct));
            Assert.True(attended.IsSuccess);
            if (!attended.Value) return;
        }
        Assert.Fail("The taps of the load were not exhausted.");
    }

    private static Task<bool> SetModeAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact, WhatsAppConversationalLoad load,
        WhatsAppConversationMode mode) => host.InTransactionAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var row = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contact.ContactId, Ct);
        row.ChangeMode(mode, null, host.Clock.GetUtcNow().UtcDateTime);
        var active = await db.Set<WhatsAppConversationalLoad>().SingleAsync(item => item.Id == load.Id, Ct);
        return mode == WhatsAppConversationMode.Manual ? active.Pause() : active.Resume();
    }, Ct);

    private static Task<ArquitecturaBase.Domain.Results.Result> DiscardAsync(WhatsAppAssistantScenario host, Guid actor, WhatsAppAssistantContact contact,
        WhatsAppConversationalLoad load, long revision) => host.ScopeAsync(services =>
            ActivatorUtilities.CreateInstance<WhatsAppConversationalLoadMaintenanceService>(services, new FixedCurrentUser(actor))
                .DiscardAsync(new DiscardWhatsAppConversationalLoadRequest(contact.ContactId, load.Id, revision), Ct));

    private static Task<WhatsAppConversationalLoad> LoadAsync(WhatsAppAssistantScenario host, Guid loadId) => host.ScopeAsync(services =>
        services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppConversationalLoad>().AsNoTracking().SingleAsync(item => item.Id == loadId, Ct));

    private static Task<bool> MarkedAsync(WhatsAppAssistantScenario host, Guid tapId) => host.ScopeAsync(async services =>
        (await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().AsNoTracking().SingleAsync(item => item.Id == tapId, Ct))
            .AssistantProcessedAtUtc is not null);

    private static Task<WhatsAppAssistantRequest?> ReferenceAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact, Guid tapId) =>
        host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.ContactId == contact.ContactId && row.SourceMessageId == tapId, Ct));

    private static async Task<string?> ReplyAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact, Guid tapId)
    {
        var reference = await ReferenceAsync(host, contact, tapId);
        Assert.NotNull(reference?.OutgoingId);
        return await host.ScopeAsync(async services => (await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>()
            .AsNoTracking().SingleAsync(row => row.Id == reference.OutgoingId, Ct)).Body);
    }

    private static Task<ArquitecturaBase.Application.Models.StructuredData.StructuredRecordOrigin[]> OriginsAsync(WhatsAppAssistantScenario host, Guid reader,
        params Guid[] receipts) => host.ScopeAsync(async services =>
    {
        var origins = new List<ArquitecturaBase.Application.Models.StructuredData.StructuredRecordOrigin>();
        foreach (var source in services.GetServices<IStructuredRecordOriginSource>()) origins.AddRange(await source.ListAsync(reader, receipts, Ct));
        return origins.ToArray();
    });

    private static Task<int> OutgoingCountAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact) => host.ScopeAsync(services =>
        services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>().CountAsync(row => row.ContactId == contact.ContactId, Ct));

    // Rule 2: the row stays, without its values, in the database too.
    private static Task<int> ColumnNullsAsync(WhatsAppAssistantScenario host, Guid loadId) => host.ScopeAsync(services =>
        services.GetRequiredService<ApplicationDbContext>().Database.SqlQuery<int>(
            $"""SELECT COUNT(*)::int AS "Value" FROM "WhatsAppConversationalLoads" WHERE "Id" = {loadId} AND ("ValuesJson" IS NOT NULL OR "FilesJson" IS NOT NULL)""")
            .SingleAsync(Ct));

    private static string Saved(long number) =>
        $"Listo: guardé tu respuesta con el número {number.ToString(System.Globalization.CultureInfo.InvariantCulture)}.";

    private sealed class FixedCurrentUser(Guid userId) : ICurrentUser
    {
        public Guid? UserId => userId;
        public bool IsAuthenticated => true;
    }
}
