using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

// Fase 7 (AB-248) with PostgreSQL, simulated Meta and a neutral support port double (no module names):
// text and audio reach the proposed support request, «Cambiar algo» and missing data continue PreviousRequestId,
// stale buttons are rejected, spreadsheets and Manual mode do not request or propose it, and mixed actions hand off.
[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppAssistantSupportIntegrationTests(ApiFactory factory)
{
    private static readonly AssistantCapabilityReference SupportCapability = new("support.propose-request", 1);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Text_and_audio_reach_the_proposed_support_request_dispatch_to_meta_without_counting_offers_and_keep_the_agent_why()
    {
        var port = new NeutralSupportChannel();
        await using var host = await CreateHostAsync(port);
        var textContact = await host.ContactAsync(Ct, automatic: true);

        var textTurn = await ProposeAsync(
            host,
            textContact.ContactId,
            new SupportRequestProposalPayload("problem", "No exporta la planilla", "Al tocar exportar muestra un error general.", null));

        Assert.Contains(SupportCapability, textTurn.Operation!.Context.AllowedCapabilities);
        var textReference = await ReferenceAsync(host, textTurn.RequestId);
        Assert.Equal(WhatsAppAssistantRequestState.Sent, textReference.State);
        var textOutgoing = await DispatchOutgoingAsync(host, textReference.OutgoingId!.Value);
        Assert.Equal(WhatsAppOutgoingMessageState.Accepted, textOutgoing.State);
        Assert.Equal(
            "*Pedido al soporte de la app · Problema*\n*No exporta la planilla*\n*Qué pasó:* Al tocar exportar muestra un error general.\nLe llega al soporte de la app con tu nombre y tu correo.",
            textOutgoing.Body);
        Assert.Equal(["Crear pedido", "Cambiar algo"], textOutgoing.QuickReplies.Select(button => button.Title));
        var day = host.Clock.GetUtcNow().UtcDateTime.Date;
        Assert.Equal(0, await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantReader>().CountOffersAsync(textContact.ContactId, day, day.AddDays(1), Ct)));

        using (var client = host.Client(await ConfigureOperatorAsync(host)))
        {
            using var saved = await client.PutAsJsonAsync("/api/whatsapp/assistant-agent", DefaultSavedAgent(), Ct);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        }

        var audioContact = await AudioContactAsync(host, "Me gustaría sumar un filtro por fecha en el listado.");
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        var audioTurn = await ProposeAsync(
            host,
            audioContact.ContactId,
            new SupportRequestProposalPayload("improvement", "Filtro por fecha", "Sumar un filtro por rango de fechas en el listado.", null));

        Assert.Equal("Me gustaría sumar un filtro por fecha en el listado.", audioTurn.Operation!.Text);
        Assert.Contains(SupportCapability, audioTurn.Operation.Context.AllowedCapabilities);
        var audioReference = await ReferenceAsync(host, audioTurn.RequestId);
        var audioOutgoing = await DispatchOutgoingAsync(host, audioReference.OutgoingId!.Value);
        Assert.Equal(WhatsAppOutgoingMessageState.Accepted, audioOutgoing.State);
        Assert.StartsWith("*Pedido al soporte de la app · Mejora*\n*Filtro por fecha*", audioOutgoing.Body, StringComparison.Ordinal);

        using var readerClient = host.Client(host.FirstOperator);
        using var thread = await readerClient.GetAsync($"/api/whatsapp/chats/{audioContact.ContactId}/messages", Ct);
        Assert.Equal(HttpStatusCode.OK, thread.StatusCode);
        var reply = (await thread.ReadJsonAsync()).GetProperty("messages").EnumerateArray()
            .Single(message => message.GetProperty("direction").GetString() == "Outbound")
            .GetProperty("assistantReply");
        Assert.Equal(
            ("SupportRequest", "Own", "Cuenta un problema con la app o pide una mejora."),
            (reply.GetProperty("kind").GetString(), reply.GetProperty("caseSource").GetString(), reply.GetProperty("caseTitle").GetString()));
    }

    [Fact]
    public async Task Change_something_continues_the_operation_and_buttons_from_an_older_proposal_answer_that_it_changed()
    {
        var port = new NeutralSupportChannel();
        await using var host = await CreateHostAsync(port);
        var contact = await host.ContactAsync(Ct, automatic: true);

        var first = await ProposeAsync(
            host,
            contact.ContactId,
            new SupportRequestProposalPayload("problem", "Título inicial", "Detalle inicial.", null));
        var firstOutgoing = await OutgoingAsync(host, (await ReferenceAsync(host, first.RequestId)).OutgoingId!.Value);

        var changeTap = await TapAsync(host, contact.ContactId, firstOutgoing.QuickReplies[1].Id);
        await ProcessSupportTapAsync(host, contact.ContactId);
        var changeReply = await DispatchOutgoingAsync(host, (await TapReplyAsync(host, contact.ContactId, changeTap)).Id);
        Assert.Equal((WhatsAppOutgoingMessageState.Accepted, "Contame qué cambio, por escrito o con un audio."), (changeReply.State, changeReply.Body));
        Assert.Equal(first.RequestId, await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantReader>().FindChangeRequestAsync(contact.ContactId, Ct)));

        host.Clock.Advance(TimeSpan.FromMinutes(1));
        await host.AddNewerSourceAsync(contact, Ct);
        var second = await ProposeAsync(
            host,
            contact.ContactId,
            new SupportRequestProposalPayload("problem", "Título corregido", "Detalle corregido.", null));
        Assert.Equal(first.RequestId, second.Operation!.PreviousRequestId);
        Assert.Equal(second.RequestId, await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantReader>().FindLatestSupportRequestAsync(contact.ContactId, Ct)));

        var staleTap = await TapAsync(host, contact.ContactId, firstOutgoing.QuickReplies[1].Id);
        await ProcessSupportTapAsync(host, contact.ContactId);
        var staleReply = await TapReplyAsync(host, contact.ContactId, staleTap);
        Assert.Equal("Esa propuesta ya cambió. Usá los botones de la última.", staleReply.Body);
        Assert.Null(await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantReader>().FindChangeRequestAsync(contact.ContactId, Ct)));
    }

    [Fact]
    public async Task Missing_description_and_missing_kind_ask_their_fixed_questions_and_continue_the_operation()
    {
        var port = new NeutralSupportChannel();
        await using var host = await CreateHostAsync(port);
        var contact = await host.ContactAsync(Ct, automatic: true);

        var missingDescription = await ProposeAsync(
            host,
            contact.ContactId,
            new SupportRequestProposalPayload("problem", null, null, "description"));
        var descriptionQuestion = await OutgoingAsync(host, (await ReferenceAsync(host, missingDescription.RequestId)).OutgoingId!.Value);
        Assert.Equal(
            (WhatsAppOutgoingMessageKind.Text, "Contame qué pasó: qué estabas haciendo y qué salió. Mandalo por escrito o con un audio, y si tenés una captura, mandala también."),
            (descriptionQuestion.Kind, descriptionQuestion.Body));

        host.Clock.Advance(TimeSpan.FromMinutes(1));
        await host.AddNewerSourceAsync(contact, Ct);
        var missingKind = await ProposeAsync(
            host,
            contact.ContactId,
            new SupportRequestProposalPayload(null, "Orden en reportes", "No encuentro cómo ordenar por fecha.", "kind"));
        Assert.Equal(missingDescription.RequestId, missingKind.Operation!.PreviousRequestId);
        var kindQuestion = await DispatchOutgoingAsync(host, (await ReferenceAsync(host, missingKind.RequestId)).OutgoingId!.Value);
        Assert.Equal(
            (WhatsAppOutgoingMessageState.Accepted, WhatsAppOutgoingMessageKind.QuickReplies, "¿Es algo que no anda o una mejora?"),
            (kindQuestion.State, kindQuestion.Kind, kindQuestion.Body));
        Assert.Equal(["Algo que no anda", "Una mejora"], kindQuestion.QuickReplies.Select(button => button.Title));

        host.Clock.Advance(TimeSpan.FromMinutes(1));
        await TapKindAsync(host, contact.ContactId, kindQuestion.QuickReplies[0].Id, "Algo que no anda");
        var completed = await ProposeAsync(
            host,
            contact.ContactId,
            new SupportRequestProposalPayload("problem", "Orden en reportes", "No encuentro cómo ordenar por fecha.", null));
        Assert.Equal(missingKind.RequestId, completed.Operation!.PreviousRequestId);
        Assert.Equal(WhatsAppOutgoingMessageKind.QuickReplies, (await OutgoingAsync(host, (await ReferenceAsync(host, completed.RequestId)).OutgoingId!.Value)).Kind);
    }

    [Fact]
    public async Task Spreadsheets_and_manual_mode_do_not_offer_support_and_mixed_actions_hand_off()
    {
        var port = new NeutralSupportChannel();
        var authoring = new WhatsAppAuthoringChannelDouble();
        await using var host = await WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<ISupportRequestChannel>(port));
            services.Replace(ServiceDescriptor.Singleton<IStructuredAuthoringProposalChannel>(authoring));
        }));

        var manual = await host.ContactAsync(Ct, automatic: false);
        var manualWork = await host.ScopeAsync(async services => (await services.GetRequiredService<IWhatsAppAssistantDispatchService>().PrepareAsync(manual.ContactId, Ct)).Value);
        Assert.Null(manualWork);

        var spreadsheetContact = await SpreadsheetContactAsync(host);
        var spreadsheetWork = await host.ScopeAsync(async services => (await services.GetRequiredService<IWhatsAppAssistantDispatchService>().PrepareAsync(spreadsheetContact.ContactId, Ct)).Value);
        Assert.NotNull(spreadsheetWork);
        Assert.DoesNotContain(SupportCapability, spreadsheetWork.Operation!.Context.AllowedCapabilities);

        var decline = new AssistantOperationResponse(
            spreadsheetWork.RequestId,
            "completed",
            new AssistantObservedProposal(Guid.NewGuid(), Guid.NewGuid(), new(WhatsAppAuthoringChannelDouble.DeclineId, 1), new EmptyPayload()),
            new("http-fixture", 1, "http-fixture", 1, spreadsheetWork.Operation.OccurredAtUtc, spreadsheetWork.Operation.Context.ChannelId),
            null);
        host.Operations.Complete(decline);
        await host.CompleteOutcomeAsync(spreadsheetContact.ContactId, decline, Ct);
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        await host.AddNewerSourceAsync(spreadsheetContact, Ct);
        var spreadsheetContinuation = await host.ScopeAsync(async services => (await services.GetRequiredService<IWhatsAppAssistantDispatchService>().PrepareAsync(spreadsheetContact.ContactId, Ct)).Value);
        Assert.Equal(spreadsheetWork.RequestId, spreadsheetContinuation!.Operation!.PreviousRequestId);
        Assert.DoesNotContain(SupportCapability, spreadsheetContinuation.Operation.Context.AllowedCapabilities);

        using (var client = host.Client(await ConfigureOperatorAsync(host)))
        {
            using var saved = await client.PutAsJsonAsync("/api/whatsapp/assistant-agent", DefaultSavedAgent(), Ct);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        }

        var mixedContact = await host.ContactAsync(Ct, automatic: true);
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        var mixedWork = await host.ScopeAsync(async services => (await services.GetRequiredService<IWhatsAppAssistantDispatchService>().PrepareAsync(mixedContact.ContactId, Ct)).Value);
        var mixedProposal = new AssistantObservedProposal(
            Guid.NewGuid(),
            Guid.NewGuid(),
            SupportCapability,
            new SupportRequestProposalPayload("problem", "No anda", "Error en pantalla.", null));
        var extraReply = new AssistantObservedProposal(
            Guid.NewGuid(),
            Guid.NewGuid(),
            new("whatsapp.reply", 1),
            new WhatsAppAssistantReplyPayload("exactText", "own", Guid.Parse("018f0000-0000-7000-8000-00000000a001"), "Pregunta por el horario", "Horario.", "Abrimos de 9 a 18.", null, null, null));
        var mixedOutcome = new AssistantOperationResponse(
            mixedWork!.RequestId,
            "completed",
            mixedProposal,
            new("http-fixture", 1, "http-fixture", 1, mixedWork.Operation!.OccurredAtUtc, mixedWork.Operation.Context.ChannelId),
            null)
        {
            Proposals = [mixedProposal, extraReply],
        };
        host.Operations.Complete(mixedOutcome);
        await host.CompleteOutcomeAsync(mixedContact.ContactId, mixedOutcome, Ct);

        var handedOff = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().AsNoTracking()
            .SingleAsync(row => row.Id == mixedContact.ContactId, Ct));
        Assert.Equal("replyNotAllowed", handedOff.HandoffReasonCode);
        Assert.Empty(await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>().AsNoTracking()
            .Where(row => row.ContactId == mixedContact.ContactId && row.Kind == WhatsAppOutgoingMessageKind.QuickReplies).ToListAsync(Ct)));
    }

    private Task<WhatsAppAssistantScenario> CreateHostAsync(ISupportRequestChannel port) =>
        WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton(port))));

    private static async Task<WhatsAppAssistantWorkResponse> ProposeAsync(
        WhatsAppAssistantScenario host,
        Guid contactId,
        SupportRequestProposalPayload payload)
    {
        var work = await host.ScopeAsync(async services => (await services.GetRequiredService<IWhatsAppAssistantDispatchService>().PrepareAsync(contactId, Ct)).Value);
        Assert.NotNull(work);
        var operation = Assert.IsType<AssistantOperationRequest>(work.Operation);
        var outcome = new AssistantOperationResponse(
            work.RequestId,
            "completed",
            new AssistantObservedProposal(Guid.NewGuid(), Guid.NewGuid(), SupportCapability, payload),
            new("http-fixture", 1, "http-fixture", 1, operation.OccurredAtUtc, operation.Context.ChannelId),
            null);
        host.Operations.Complete(outcome);
        await host.CompleteOutcomeAsync(contactId, outcome, Ct);
        return work;
    }

    private static async Task<WhatsAppAssistantContact> AudioContactAsync(WhatsAppAssistantScenario host, string transcript)
    {
        var contact = await host.ContactAsync(Ct, automatic: true);
        await host.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var row = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contact.ContactId, Ct);
            var first = await db.Set<WhatsAppMessage>().SingleAsync(item => item.Id == contact.SourceMessageId, Ct);
            var now = host.Clock.GetUtcNow().UtcDateTime;
            first.MarkAssistantProcessed(now);
            var audio = WhatsAppMessage.Inbound(row.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Audio, null, null, now.AddSeconds(5));
            audio.Classify(WhatsAppMessagePurpose.Business);
            audio.SetInboundSequence(row.RegisterInboundMessage());
            audio.MarkProcessed(now.AddSeconds(5));
            Assert.True(audio.SetAudioDescriptor("123456", "audio/ogg", new string('a', 64)));
            Assert.True(audio.StoreAudio("whatsapp/audio/" + audio.Id.ToString("N") + ".ogg", 120).IsSuccess);
            var requestId = audio.RequestAudioNormalization(Guid.NewGuid(), "{}", row.LinkRevision, now.AddDays(30), now.AddSeconds(5));
            Assert.True(requestId.IsSuccess);
            Assert.True(audio.CompleteAudio(requestId.Value, transcript, now.AddSeconds(6)).IsSuccess);
            row.RecordInbound(row.WaId, row.UserIdentifier, row.ProfileName, now.AddSeconds(5));
            db.Add(audio);
            return audio.Id;
        }, Ct);
        return contact;
    }

    private static async Task<WhatsAppAssistantContact> SpreadsheetContactAsync(WhatsAppAssistantScenario host)
    {
        var contact = await host.ContactAsync(Ct, automatic: true);
        await host.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var row = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contact.ContactId, Ct);
            var first = await db.Set<WhatsAppMessage>().SingleAsync(item => item.Id == contact.SourceMessageId, Ct);
            var now = host.Clock.GetUtcNow().UtcDateTime;
            first.MarkAssistantProcessed(now);
            var sheet = WhatsAppMessage.Inbound(row.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Spreadsheet, "Armá un catálogo con esta planilla", null, now.AddSeconds(5));
            sheet.Classify(WhatsAppMessagePurpose.Business);
            sheet.SetInboundSequence(row.RegisterInboundMessage());
            sheet.MarkProcessed(now.AddSeconds(5));
            var sha = new string('b', 64);
            var prepared = JsonSerializer.Serialize(
                new StructuredSpreadsheet("datos.csv", StructuredSpreadsheetKind.Csv, "text/csv", 32, sha, "", 2, 2,
                    [new(1, new Dictionary<string, string> { ["A"] = "Código", ["B"] = "Texto" })]),
                JsonSerializerOptions.Web);
            Assert.True(sheet.SetSpreadsheetDescriptor("654321", "text/csv", sha, "datos.csv"));
            Assert.True(sheet.StoreSpreadsheet("whatsapp/documents/" + sheet.Id.ToString("N") + ".csv", 32, sha, prepared).IsSuccess);
            row.RecordInbound(row.WaId, row.UserIdentifier, row.ProfileName, now.AddSeconds(5));
            db.Add(sheet);
            return sheet.Id;
        }, Ct);
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        return contact;
    }

    private static Task<Guid> ConfigureOperatorAsync(WhatsAppAssistantScenario host) => host.InTransactionAsync(async services =>
    {
        var role = "support-agent-cfg-" + Guid.NewGuid().ToString("N");
        await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, [WhatsAppPermissions.ConfigureAssistant, WhatsAppPermissions.Read], Ct);
        await services.GetRequiredService<IUserRepository>().SetRolesAsync(host.FirstOperator, [role], Ct);
        return host.FirstOperator;
    }, Ct);

    private static object DefaultSavedAgent() => new
    {
        expectedRevision = 0,
        originalCulture = "es",
        supportCaseActive = true,
        profile = new
        {
            name = "Asistente",
            introduction = "Soy el asistente.",
            tone = "Claro.",
            does = "Ayuda.",
            doesNot = "No inventa.",
            handoffMessage = new { es = "Te paso con una persona.", en = (string?)null },
        },
        cases = new object[]
        {
            new
            {
                id = Guid.Parse("018f0000-0000-7000-8000-00000000a001"),
                when = "Pregunta por el horario",
                inputType = "Any",
                isActive = true,
                action = new { kind = "ExactText", text = new { es = "Abrimos de 9 a 18.", en = (string?)null } },
            },
        },
        fallback = new { kind = "NoReply" },
        limits = new
        {
            blockedTopics = Array.Empty<string>(),
            cannotPromise = "",
            maxReplyLength = 400,
            dailyReplyLimit = 10,
            dailyOfferLimit = 2,
            allowedActions = new[] { "SendForm", "ExactText", "DraftedReply", "AskButtons", "Handoff", "NoReply" },
            maxSpreadsheetLoads = 3,
            maxDocumentPages = 10,
            declinedReofferDays = (int?)null,
        },
    };

    private static async Task<WhatsAppOutgoingMessage> DispatchOutgoingAsync(WhatsAppAssistantScenario host, Guid outgoingId)
    {
        var worker = host.Host.Services.GetRequiredService<WhatsAppOutgoingBackgroundService>();
        for (var turn = 0; turn < 10 && (await OutgoingAsync(host, outgoingId)).State == WhatsAppOutgoingMessageState.Pending; turn++)
        {
            if (!await worker.ProcessNextAsync(Ct))
                await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, Ct);
        }

        return await OutgoingAsync(host, outgoingId);
    }

    private static Task<WhatsAppAssistantRequest> ReferenceAsync(WhatsAppAssistantScenario host, Guid requestId) => host.ScopeAsync(services =>
        services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>().AsNoTracking().SingleAsync(row => row.RequestId == requestId, Ct));

    private static Task<WhatsAppOutgoingMessage> OutgoingAsync(WhatsAppAssistantScenario host, Guid outgoingId) => host.ScopeAsync(services =>
        services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>().AsNoTracking().SingleAsync(row => row.Id == outgoingId, Ct));

    private static async Task<WhatsAppOutgoingMessage> TapReplyAsync(WhatsAppAssistantScenario host, Guid contactId, Guid tapId)
    {
        var reference = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>().AsNoTracking()
            .SingleAsync(row => row.ContactId == contactId && row.SourceMessageId == tapId, Ct));
        Assert.Equal(WhatsAppAssistantRequestState.Sent, reference.State);
        return await OutgoingAsync(host, reference.OutgoingId!.Value);
    }

    private static async Task ProcessSupportTapAsync(WhatsAppAssistantScenario host, Guid contactId) =>
        Assert.True((await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantSupportService>().ProcessTapAsync(contactId, Ct))).IsSuccess);

    private static Task<Guid> TapAsync(WhatsAppAssistantScenario host, Guid contactId, string replyId) => host.InTransactionAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var contact = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contactId, Ct);
        var now = host.Clock.GetUtcNow().UtcDateTime;
        var message = WhatsAppMessage.Inbound(contact.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.ButtonReply, "Botón", replyId, now);
        message.Classify(WhatsAppMessagePurpose.Business);
        message.SetInboundSequence(contact.RegisterInboundMessage());
        message.MarkProcessed(now);
        contact.RecordInbound(contact.WaId, contact.UserIdentifier, contact.ProfileName, now);
        db.Add(message);
        Assert.True(WhatsAppAssistantSupportReplyCodec.TryParse(replyId, out _, out _, out _));
        return message.Id;
    }, Ct);

    private static Task<Guid> TapKindAsync(WhatsAppAssistantScenario host, Guid contactId, string replyId, string title) => host.InTransactionAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var contact = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contactId, Ct);
        var now = host.Clock.GetUtcNow().UtcDateTime;
        var message = WhatsAppMessage.Inbound(contact.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.ButtonReply, title, replyId, now);
        message.Classify(WhatsAppMessagePurpose.Business);
        message.SetInboundSequence(contact.RegisterInboundMessage());
        message.MarkProcessed(now);
        contact.RecordInbound(contact.WaId, contact.UserIdentifier, contact.ProfileName, now);
        db.Add(message);
        Assert.True(WhatsAppAssistantSupportReplyCodec.TryParseKind(replyId, out _, out _));
        return message.Id;
    }, Ct);

    private sealed record EmptyPayload : AssistantCapabilityPayload;

    private sealed class NeutralSupportChannel : ISupportRequestChannel
    {
        public Task<SupportRequestAccess> FindAccessAsync(Guid requesterUserId, CancellationToken cancellationToken) =>
            Task.FromResult(new SupportRequestAccess(
                SupportRequestChannelAvailability.Available,
                true,
                SupportCapability,
                new SupportRequestLimits(5, 5_000_000, 120, 4000)));

        public Task<Result<SupportRequestCreatedResponse>> CreateAsync(SupportRequestCreationRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Failure<SupportRequestCreatedResponse>(Error.Conflict("Test.Support.NotExpected", "Not expected in AB-248.")));
    }
}
