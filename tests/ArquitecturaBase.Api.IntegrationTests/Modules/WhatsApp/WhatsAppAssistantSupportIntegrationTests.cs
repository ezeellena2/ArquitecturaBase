using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Assistant;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkiaSharp;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

// Fase 7 (AB-248) with PostgreSQL, simulated Meta and a neutral support port double (no module names):
// text and audio reach the proposed support request, «Cambiar algo» and missing data continue PreviousRequestId,
// stale buttons are rejected, spreadsheets and Manual mode do not request or propose it, and mixed actions hand off.
[Collection(ApiTestGroup.Name)]
public sealed partial class WhatsAppAssistantSupportIntegrationTests(ApiFactory factory)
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

    [Theory]
    [InlineData("es", 1, 2)]
    [InlineData("en", 2, 1)]
    public async Task A_review_and_correction_survive_a_version_change_and_only_the_latest_confirmation_creates_the_request(
        string culture, int firstVersion, int nextVersion)
    {
        var es = culture == "es";
        var port = NeutralSupportChannel.Creating(CreatedSupportRequestId, "SOP-350");
        port.Offered = SupportCapability with { Version = firstVersion };
        await using var host = await CreateHostAsync(port);
        var contact = await host.ContactAsync(Ct, automatic: true, culture);
        var initial = new SupportRequestProposalPayload("problem", es ? "No abre el informe" : "Report won't open",
            es ? "No puedo abrir el informe." : "I can't open the report.", null);
        var first = await ProposeAsync(host, contact.ContactId, initial,
            beforeCompletion: () => port.Offered = SupportCapability with { Version = nextVersion });
        var firstOutgoing = await OutgoingAsync(host, (await ReferenceAsync(host, first.RequestId)).OutgoingId!.Value);
        Assert.Contains(initial.Title!, firstOutgoing.Body, StringComparison.Ordinal);
        Assert.Contains(initial.Description!, firstOutgoing.Body, StringComparison.Ordinal);
        Assert.Equal(es ? ["Crear pedido", "Cambiar algo"] : new[] { "Create request", "Change something" },
            firstOutgoing.QuickReplies.Select(button => button.Title));

        var changeTap = await TapAsync(host, contact.ContactId, firstOutgoing.QuickReplies[1].Id);
        await ProcessSupportTapAsync(host, contact.ContactId);
        var changeReply = await DispatchOutgoingAsync(host, (await TapReplyAsync(host, contact.ContactId, changeTap)).Id);
        Assert.Equal(WhatsAppOutgoingMessageState.Accepted, changeReply.State);
        Assert.Equal(es ? "Contame qué cambio, por escrito o con un audio." : "Tell me what to change, in writing or with an audio.", changeReply.Body);
        Assert.Equal(first.RequestId, await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantReader>().FindChangeRequestAsync(contact.ContactId, Ct)));

        host.Clock.Advance(TimeSpan.FromMinutes(1));
        await host.AddNewerSourceAsync(contact, Ct);
        var corrected = initial with { Description = es ? "No puedo abrir el informe en el celular." : "I can't open the report on my phone." };
        var second = await ProposeAsync(host, contact.ContactId, corrected,
            beforeCompletion: () => port.Offered = SupportCapability with { Version = firstVersion });
        Assert.Equal(first.RequestId, second.Operation!.PreviousRequestId);
        Assert.Contains(SupportCapability with { Version = nextVersion }, second.Operation.Context.AllowedCapabilities);
        Assert.Equal(second.RequestId, await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantReader>().FindLatestSupportRequestAsync(contact.ContactId, Ct)));
        var reference = await ReferenceAsync(host, second.RequestId);
        var latest = await OutgoingAsync(host, reference.OutgoingId!.Value);
        Assert.Contains(corrected.Description, latest.Body, StringComparison.Ordinal);

        var staleTap = await TapAsync(host, contact.ContactId, firstOutgoing.QuickReplies[1].Id);
        await ProcessSupportTapAsync(host, contact.ContactId);
        var staleReply = await TapReplyAsync(host, contact.ContactId, staleTap);
        Assert.Equal(es ? "Esa propuesta ya cambió. Usá los botones de la última." : "That proposal changed. Use the buttons of the latest one.", staleReply.Body);
        Assert.Null(await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantReader>().FindChangeRequestAsync(contact.ContactId, Ct)));
        Assert.Empty(port.CreatedRequests);

        var create = await TapAsync(host, contact.ContactId, latest.QuickReplies[0].Id);
        await ProcessSupportTapAsync(host, contact.ContactId);
        await ProcessSupportTapAsync(host, contact.ContactId);
        var created = Assert.Single(port.CreatedRequests);
        Assert.Equal((contact.RecipientId, reference.ProposalId!.Value, SupportRequestKind.Problem, corrected.Title, corrected.Description),
            (created.RequesterUserId, created.ProposalId, created.Kind, created.Title, created.Description));
        Assert.Contains(SupportCapability with { Version = nextVersion }, host.Operations.ReadContexts[^1].AllowedCapabilities);
        await AssertSupportReplySentAsync(host, contact.ContactId, create, es ? "Listo: tu pedido es SOP-350." : "Done: your request is SOP-350.");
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
            services.AddSingleton<IAssistantCapabilitySource>(new NeutralSupportCapabilitySource(SupportCapability));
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
            new AssistantObservedProposal(Guid.NewGuid(), Guid.NewGuid(), new(WhatsAppAuthoringChannelDouble.DeclineId, 1), new EmptyPayload(),
                AssistantCapabilityRole.Authoring),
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
            new SupportRequestProposalPayload("problem", "No anda", "Error en pantalla.", null), AssistantCapabilityRole.SupportRequest);
        var extraReply = new AssistantObservedProposal(
            Guid.NewGuid(),
            Guid.NewGuid(),
            new("whatsapp.reply", 1),
            new WhatsAppAssistantReplyPayload("exactText", "own", Guid.Parse("018f0000-0000-7000-8000-00000000a001"), "Pregunta por el horario", "Horario.", "Abrimos de 9 a 18.", null, null, null),
            AssistantCapabilityRole.None);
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

    // AB-352: what comes with a «No responder» goes out as if it had come alone, and its button finds it although it was not the first.
    [Fact]
    public async Task A_request_next_to_a_case_that_does_not_reply_goes_out_and_its_button_creates_it()
    {
        var port = new NeutralSupportChannel();
        await using var host = await CreateHostAsync(port);
        var contact = await host.ContactAsync(Ct, automatic: true);

        var turn = await ProposeAsync(host, contact.ContactId, new SupportRequestProposalPayload("problem", "No guarda", "No guarda el borrador.", null), afterNoReply: true);

        var reference = await ReferenceAsync(host, turn.RequestId);
        var proposal = await OutgoingAsync(host, reference.OutgoingId!.Value);
        Assert.Equal(["Crear pedido", "Cambiar algo"], proposal.QuickReplies.Select(reply => reply.Title));
        var createdId = Guid.Parse("0193a5c2-0000-7000-8000-000000000140");
        port.NextResult = _ => Result.Success(new SupportRequestCreatedResponse(createdId, "SOP-140"));
        var tap = await TapAsync(host, contact.ContactId, proposal.QuickReplies[0].Id);
        await ProcessSupportTapAsync(host, contact.ContactId);
        Assert.StartsWith("Listo: tu pedido es SOP-140.", (await TapReplyAsync(host, contact.ContactId, tap)).Body, StringComparison.Ordinal);
        Assert.Equal(reference.ProposalId, Assert.Single(port.CreatedRequests).ProposalId);
    }

    [Fact]
    public async Task Audio_creates_the_request_and_handles_with_and_without_ticket_key_double_tap_rate_limit_lost_permission_and_unlinked_number()
    {
        var port = new NeutralSupportChannel();
        await using var host = await CreateHostAsync(port);

        // 1. Audio -> proposal -> «Crear pedido» with ticket key, then second tap («Ese pedido ya lo creé: es SOP-132.»).
        var audioContact = await AudioContactAsync(host, "Al exportar las respuestas no sale la columna de fotos.");
        var audioTurn = await ProposeAsync(
            host,
            audioContact.ContactId,
            new SupportRequestProposalPayload("problem", "El Excel sale sin fotos", "Al exportar no incluye la columna de fotos.", null));
        var audioReference = await ReferenceAsync(host, audioTurn.RequestId);
        var audioProposal = await OutgoingAsync(host, audioReference.OutgoingId!.Value);

        var createdId = Guid.Parse("0193a5c2-0000-7000-8000-000000000132");
        port.NextResult = _ => Result.Success(new SupportRequestCreatedResponse(createdId, "SOP-132"));

        var firstTap = await TapAsync(host, audioContact.ContactId, audioProposal.QuickReplies[0].Id);
        await ProcessSupportTapAsync(host, audioContact.ContactId);
        var createdReply = await DispatchOutgoingAsync(host, (await TapReplyAsync(host, audioContact.ContactId, firstTap)).Id);
        Assert.Equal(WhatsAppOutgoingMessageState.Accepted, createdReply.State);
        Assert.StartsWith("Listo: tu pedido es SOP-132. Lo seguís en la app: http", createdReply.Body, StringComparison.Ordinal);
        Assert.EndsWith($"/soporte/{createdId:D}", createdReply.Body, StringComparison.Ordinal);
        var firstCreated = Assert.Single(port.CreatedRequests);
        Assert.Equal((audioContact.RecipientId, SupportRequestKind.Problem, "whatsapp", audioReference.ProposalId!.Value),
            (firstCreated.RequesterUserId, firstCreated.Kind, firstCreated.ChannelOrigin, firstCreated.ProposalId));
        Assert.Empty(firstCreated.Captures);

        port.NextResult = _ => Result.Failure<SupportRequestCreatedResponse>(SupportRequestChannelErrors.AlreadyCreated(createdId, "SOP-132"));
        var secondTap = await TapAsync(host, audioContact.ContactId, audioProposal.QuickReplies[0].Id);
        await ProcessSupportTapAsync(host, audioContact.ContactId);
        var duplicateReply = await DispatchOutgoingAsync(host, (await TapReplyAsync(host, audioContact.ContactId, secondTap)).Id);
        Assert.Equal((WhatsAppOutgoingMessageState.Accepted, "Ese pedido ya lo creé: es SOP-132."), (duplicateReply.State, duplicateReply.Body));

        // 2. Response without ticket key when Jira is still sending.
        var slowContact = await AudioContactAsync(host, "Sumar un filtro por estado en la bandeja.");
        var slowTurn = await ProposeAsync(
            host,
            slowContact.ContactId,
            new SupportRequestProposalPayload("improvement", "Filtro por estado", "Sumar un filtro por estado en la bandeja.", null));
        var slowProposal = await OutgoingAsync(host, (await ReferenceAsync(host, slowTurn.RequestId)).OutgoingId!.Value);
        var pendingId = Guid.Parse("0193a5d7-0000-7000-8000-000000000133");
        port.NextResult = _ => Result.Success(new SupportRequestCreatedResponse(pendingId, null));
        var slowTap = await TapAsync(host, slowContact.ContactId, slowProposal.QuickReplies[0].Id);
        await ProcessSupportTapAsync(host, slowContact.ContactId);
        var slowReply = await DispatchOutgoingAsync(host, (await TapReplyAsync(host, slowContact.ContactId, slowTap)).Id);
        Assert.StartsWith("Listo: creé tu pedido al soporte. El número lo ves en la app: http", slowReply.Body, StringComparison.Ordinal);
        Assert.EndsWith($"/soporte/{pendingId:D}", slowReply.Body, StringComparison.Ordinal);

        // 3. Hourly rate limit in business timezone & lost permission.
        var limitedContact = await host.ContactAsync(Ct, automatic: true);
        var limitedTurn = await ProposeAsync(
            host,
            limitedContact.ContactId,
            new SupportRequestProposalPayload("problem", "No guarda", "No guarda el borrador.", null));
        var limitedProposal = await OutgoingAsync(host, (await ReferenceAsync(host, limitedTurn.RequestId)).OutgoingId!.Value);
        var expectedLocalTime = TimeZoneInfo.ConvertTime(
            host.Clock.GetUtcNow().AddMinutes(25),
            TimeZoneInfo.FindSystemTimeZoneById("America/Argentina/Buenos_Aires")).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        port.NextResult = _ => Result.Failure<SupportRequestCreatedResponse>(SupportRequestChannelErrors.RateLimited(10, 25 * 60));
        var rateTap = await TapAsync(host, limitedContact.ContactId, limitedProposal.QuickReplies[0].Id);
        await ProcessSupportTapAsync(host, limitedContact.ContactId);
        var rateReply = await DispatchOutgoingAsync(host, (await TapReplyAsync(host, limitedContact.ContactId, rateTap)).Id);
        Assert.Equal($"Llegaste al tope de 10 pedidos por hora. Probá de nuevo a las {expectedLocalTime}.", rateReply.Body);

        port.NextResult = _ => Result.Failure<SupportRequestCreatedResponse>(SupportRequestChannelErrors.Forbidden);
        var forbiddenTap = await TapAsync(host, limitedContact.ContactId, limitedProposal.QuickReplies[0].Id);
        await ProcessSupportTapAsync(host, limitedContact.ContactId);
        var forbiddenReply = await DispatchOutgoingAsync(host, (await TapReplyAsync(host, limitedContact.ContactId, forbiddenTap)).Id);
        Assert.Equal((WhatsAppOutgoingMessageState.Accepted, "Tu cuenta ya no puede pedir ayuda al soporte desde acá."),
            (forbiddenReply.State, forbiddenReply.Body));

        // 4. Unlinked number creates nothing (H20) and hears, as without permission, that the account can no longer ask from here.
        const string noLongerAllowed = "Tu cuenta ya no puede pedir ayuda al soporte desde acá.";
        int NoticesSent() => factory.WhatsApp.Messages.OfType<WhatsAppTextMessage>().Count(message => message.Body == noLongerAllowed);
        var noticesBeforeUnlink = NoticesSent();
        var countBeforeUnlink = port.CreatedRequests.Count;
        await host.InTransactionAsync(async services =>
        {
            (await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().SingleAsync(row => row.Id == limitedContact.ContactId, Ct)).UnlinkUser();
            return true;
        }, Ct);
        var unlinkedTap = await TapAsync(host, limitedContact.ContactId, limitedProposal.QuickReplies[0].Id);
        await ProcessSupportTapAsync(host, limitedContact.ContactId);
        Assert.Equal(countBeforeUnlink, port.CreatedRequests.Count);
        Assert.False(await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>().AsNoTracking()
            .AnyAsync(row => row.ContactId == limitedContact.ContactId && row.SourceMessageId == unlinkedTap, Ct)));
        Assert.Equal(noticesBeforeUnlink + 1, NoticesSent());

        // The tap is answered once: another round finds nothing to answer.
        await ProcessSupportTapAsync(host, limitedContact.ContactId);
        Assert.Equal((noticesBeforeUnlink + 1, countBeforeUnlink), (NoticesSent(), port.CreatedRequests.Count));
    }

    [Fact]
    public async Task Photos_pair_with_text_with_or_without_engine_reading_interpret_alone_after_ten_minutes_and_exclude_photos_over_five_megabytes()
    {
        var probe = new WhatsAppDocumentProbe();
        var inbox = new CapturingStructuredDocumentChannel { Loading = new(true, false) };
        var port = new NeutralSupportChannel();
        await using var host = await WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IPrivateFileStore>(probe));
            services.Replace(ServiceDescriptor.Singleton<IWhatsAppMediaClient>(probe));
            services.Replace(ServiceDescriptor.Singleton<IStructuredDocumentChannel>(inbox));
            services.Replace(ServiceDescriptor.Singleton<ISupportRequestChannel>(port));
            services.AddSingleton<IAssistantCapabilitySource>(new NeutralSupportCapabilitySource(SupportCapability));
        }));
        host.Operations.AllowSubmit = true;
        var reading = new StructuredDocumentReading(StructuredDocumentReadability.Readable, null, "es", "Algo salió mal · código 00-4bf92f35", false);

        // 1. Photo + text with ReadsDocuments = true: downloaded, read, counted in proposal (Fotos: 1) and passed as capture on «Crear pedido».
        probe.Bytes = SmallPng(1);
        var withText = await SupportOnlyContactAsync(host);
        var photoWithTextWamid = await ReceiveImageAsync(host, withText, probe, "image/png", "Me sale este error al aprobar");
        await ProcessInboundAsync(host);
        var photoMessage = await MessageByWamidAsync(host, photoWithTextWamid);
        Assert.Equal(WhatsAppDocumentState.Reading, photoMessage.DocumentState);
        host.Operations.Complete(new AssistantOperationResponse(photoMessage.DocumentRequestId!.Value, "completed", null, null, null) { DocumentReading = reading });
        await ProcessInboundAsync(host);

        var submittedWithText = host.Operations.SubmitRequests[^1];
        Assert.Contains(SupportCapability, submittedWithText.Context.AllowedCapabilities);
        await CompleteSupportProposalAsync(host, withText.ContactId, submittedWithText, new("problem", "Error al aprobar", "Muestra Algo salió mal al aprobar.", null));
        var withTextOutgoing = await DispatchOutgoingAsync(host, (await ReferenceAsync(host, submittedWithText.RequestId)).OutgoingId!.Value);
        Assert.Contains("\nFotos: 1\n", withTextOutgoing.Body, StringComparison.Ordinal);

        var createdFromPhotoId = Guid.NewGuid();
        port.NextResult = _ => Result.Success(new SupportRequestCreatedResponse(createdFromPhotoId, "SOP-133"));
        var createPhotoTap = await TapAsync(host, withText.ContactId, withTextOutgoing.QuickReplies[0].Id);
        await ProcessSupportTapAsync(host, withText.ContactId);
        var createdPhotoReply = await DispatchOutgoingAsync(host, (await TapReplyAsync(host, withText.ContactId, createPhotoTap)).Id);
        Assert.StartsWith("Listo: tu pedido es SOP-133.", createdPhotoReply.Body, StringComparison.Ordinal);
        var createdWithCapture = Assert.Single(port.CreatedRequests);
        var capture = Assert.Single(createdWithCapture.Captures);
        Assert.Equal(($"whatsapp/documents/{photoMessage.Id:N}.png", "image/png", (long)probe.Bytes.Length),
            (capture.StorageKey, capture.ContentType, capture.Size));

        // 2. Photo without caption + text after it when ReadsDocuments = false: stored without ReadDocument, no handoff, attached as capture.
        host.Operations.ReadsDocuments = false;
        probe.Bytes = SmallJpeg();
        var noReadContact = await SupportOnlyContactAsync(host);
        var unreadPhotoWamid = await ReceiveImageAsync(host, noReadContact, probe, "image/jpeg", caption: null);
        await ProcessInboundAsync(host);
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        await ReceiveTextWebhookAsync(host, noReadContact, "No me deja guardar el cambio en esta pantalla");
        await ProcessInboundAsync(host);
        var unreadPhotoMsg = await MessageByWamidAsync(host, unreadPhotoWamid);
        Assert.Equal(WhatsAppDocumentState.Stored, unreadPhotoMsg.DocumentState);
        Assert.Null(unreadPhotoMsg.DocumentRequestId);
        var submittedNoRead = host.Operations.SubmitRequests[^1];
        Assert.Null(submittedNoRead.Attachment);
        await CompleteSupportProposalAsync(host, noReadContact.ContactId, submittedNoRead, new("problem", "No guarda cambios", "No deja guardar el cambio.", null));
        var noReadProposal = await OutgoingAsync(host, (await ReferenceAsync(host, submittedNoRead.RequestId)).OutgoingId!.Value);
        Assert.Contains("\nFotos: 1\n", noReadProposal.Body, StringComparison.Ordinal);
        var createNoReadTap = await TapAsync(host, noReadContact.ContactId, noReadProposal.QuickReplies[0].Id);
        await ProcessSupportTapAsync(host, noReadContact.ContactId);
        Assert.Equal("image/jpeg", Assert.Single(port.CreatedRequests[^1].Captures).ContentType);

        // 3. Standalone photo of someone who can only request support: waits 10 minutes, then reads and proposes with Fotos: 1.
        host.Operations.ReadsDocuments = true;
        inbox.Loading = StructuredDocumentLoading.None;
        probe.Bytes = SmallPng(2);
        var downloadsBeforeAlone = probe.Downloads;
        var aloneContact = await SupportOnlyContactAsync(host);
        var aloneWamid = await ReceiveImageAsync(host, aloneContact, probe, "image/png", caption: null);
        await ProcessInboundAsync(host);
        Assert.Equal(downloadsBeforeAlone, probe.Downloads);
        host.Clock.Advance(TimeSpan.FromMinutes(9));
        await ProcessInboundAsync(host);
        Assert.Equal(downloadsBeforeAlone, probe.Downloads);

        host.Clock.Advance(TimeSpan.FromMinutes(1));
        await ProcessInboundAsync(host);
        var aloneMsg = await MessageByWamidAsync(host, aloneWamid);
        Assert.Equal((downloadsBeforeAlone + 1, WhatsAppDocumentState.Reading), (probe.Downloads, aloneMsg.DocumentState));
        host.Operations.Complete(new AssistantOperationResponse(aloneMsg.DocumentRequestId!.Value, "completed", null, null, null) { DocumentReading = reading });
        await ProcessInboundAsync(host);
        var submittedAlone = host.Operations.SubmitRequests[^1];
        Assert.Contains(SupportCapability, submittedAlone.Context.AllowedCapabilities);
        await CompleteSupportProposalAsync(host, aloneContact.ContactId, submittedAlone, new("problem", "Error en pantalla", "Aparece Algo salió mal.", null));
        var aloneProposal = await OutgoingAsync(host, (await ReferenceAsync(host, submittedAlone.RequestId)).OutgoingId!.Value);
        Assert.Contains("\nFotos: 1\n", aloneProposal.Body, StringComparison.Ordinal);

        // 4. Photo over 5 MiB (<= 10 MiB): downloaded and read, excluded from Fotos: N and from Captures on «Crear pedido».
        probe.Bytes = LargePngOverFiveMegabytes();
        Assert.InRange(probe.Bytes.Length, 5 * 1024 * 1024 + 1, StructuredAttachmentLimits.MaximumBytes);
        var overFiveContact = await SupportOnlyContactAsync(host);
        var bigWamid = await ReceiveImageAsync(host, overFiveContact, probe, "image/png", "Se traba al abrir esta vista");
        await ProcessInboundAsync(host);
        var bigMsg = await MessageByWamidAsync(host, bigWamid);
        Assert.Equal(WhatsAppDocumentState.Reading, bigMsg.DocumentState);
        host.Operations.Complete(new AssistantOperationResponse(bigMsg.DocumentRequestId!.Value, "completed", null, null, null) { DocumentReading = reading });
        await ProcessInboundAsync(host);
        var submittedBig = host.Operations.SubmitRequests[^1];
        await CompleteSupportProposalAsync(host, overFiveContact.ContactId, submittedBig, new("problem", "Vista trabada", "Se traba al abrir la vista.", null));
        var bigProposal = await OutgoingAsync(host, (await ReferenceAsync(host, submittedBig.RequestId)).OutgoingId!.Value);
        Assert.DoesNotContain("Fotos:", bigProposal.Body, StringComparison.Ordinal);
        var bigCreateTap = await TapAsync(host, overFiveContact.ContactId, bigProposal.QuickReplies[0].Id);
        await ProcessSupportTapAsync(host, overFiveContact.ContactId);
        Assert.Empty(port.CreatedRequests[^1].Captures);
    }

    private Task<WhatsAppAssistantScenario> CreateHostAsync(NeutralSupportChannel port) =>
        WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<ISupportRequestChannel>(port));
            services.AddScoped<IAssistantCapabilitySource>(_ => new NeutralSupportCapabilitySource(port.Offered));
        }));

    private static async Task<WhatsAppAssistantWorkResponse> ProposeAsync(
        WhatsAppAssistantScenario host,
        Guid contactId,
        SupportRequestProposalPayload payload,
        bool afterNoReply = false,
        Action? beforeCompletion = null)
    {
        var work = await host.ScopeAsync(async services => (await services.GetRequiredService<IWhatsAppAssistantDispatchService>().PrepareAsync(contactId, Ct)).Value);
        Assert.NotNull(work);
        var operation = Assert.IsType<AssistantOperationRequest>(work.Operation);
        var capability = Assert.Single(operation.Context.AllowedCapabilities, item => item.Id == SupportCapability.Id);
        beforeCompletion?.Invoke();
        var outcome = new AssistantOperationResponse(
            work.RequestId,
            "completed",
            new AssistantObservedProposal(Guid.NewGuid(), Guid.NewGuid(), capability, payload, AssistantCapabilityRole.SupportRequest),
            new("http-fixture", 1, "http-fixture", 1, operation.OccurredAtUtc, operation.Context.ChannelId),
            null);
        if (afterNoReply)
        {
            var quiet = new AssistantObservedProposal(outcome.Proposal!.TurnId, Guid.NewGuid(), new("whatsapp.reply", 2),
                new WhatsAppAssistantReplyPayload("noReply", "fallback", null, null, "Es un saludo.", null, null, null, null), AssistantCapabilityRole.None);
            outcome = outcome with { Proposal = quiet, Proposals = [quiet, outcome.Proposal] };
        }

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
        var worker = new WhatsAppOutgoingDriver(host.Host.Services);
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

    private static async Task<WhatsAppAssistantContact> SupportOnlyContactAsync(WhatsAppAssistantScenario host)
    {
        var contact = await host.ContactAsync(Ct, automatic: true);
        await host.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var first = await db.Set<WhatsAppMessage>().SingleAsync(item => item.Id == contact.SourceMessageId, Ct);
            first.MarkAssistantProcessed(host.Clock.GetUtcNow().UtcDateTime);
            // Replace the role with an empty permission set so only the neutral support port allows this account.
            var role = "support-only-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, [], Ct);
            await services.GetRequiredService<IUserRepository>().SetRolesAsync(contact.RecipientId, [role], Ct);
            return true;
        }, Ct);
        host.Clock.Advance(TimeSpan.FromMinutes(11));
        return contact;
    }

    private static async Task CompleteSupportProposalAsync(
        WhatsAppAssistantScenario host,
        Guid contactId,
        AssistantOperationRequest submitted,
        SupportRequestProposalPayload payload)
    {
        var outcome = new AssistantOperationResponse(
            submitted.RequestId,
            "completed",
            new AssistantObservedProposal(Guid.NewGuid(), Guid.NewGuid(), SupportCapability, payload, AssistantCapabilityRole.SupportRequest),
            new("http-fixture", 1, "http-fixture", 1, submitted.OccurredAtUtc, submitted.Context.ChannelId),
            null);
        host.Operations.Complete(outcome);
        await host.CompleteOutcomeAsync(contactId, outcome, Ct);
    }

    private static Task ProcessInboundAsync(WhatsAppAssistantScenario host) =>
        host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);

    private static Task<WhatsAppMessage> MessageByWamidAsync(WhatsAppAssistantScenario host, string waMessageId) =>
        host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().AsNoTracking()
            .SingleAsync(row => row.WaMessageId == waMessageId, Ct));

    private static async Task<string> ReceiveImageAsync(
        WhatsAppAssistantScenario host,
        WhatsAppAssistantContact person,
        WhatsAppDocumentProbe probe,
        string mimeType,
        string? caption)
    {
        var contact = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().AsNoTracking()
            .SingleAsync(row => row.Id == person.ContactId, Ct));
        var waMessageId = MetaWebhook.UniqueWaMessageId();
        var body = MetaWebhook.Build(
            contacts: [MetaWebhook.Contact(contact.WaId, contact.UserIdentifier, contact.ProfileName)],
            messages: [MetaWebhook.Image(
                waMessageId,
                contact.WaId,
                contact.UserIdentifier,
                host.Clock.GetUtcNow().UtcDateTime,
                caption: caption,
                mimeType: mimeType,
                sha256: Convert.ToBase64String(SHA256.HashData(probe.Bytes)))]);
        using var client = host.Client();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/whatsapp") { Content = new ByteArrayContent(body) };
        request.Headers.Add("X-Hub-Signature-256", MetaWebhook.Sign(body));
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return waMessageId;
    }

    private static async Task ReceiveTextWebhookAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact person, string text)
    {
        var contact = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().AsNoTracking()
            .SingleAsync(row => row.Id == person.ContactId, Ct));
        var body = MetaWebhook.Build(
            contacts: [MetaWebhook.Contact(contact.WaId, contact.UserIdentifier, contact.ProfileName)],
            messages: [MetaWebhook.Text(MetaWebhook.UniqueWaMessageId(), contact.WaId, contact.UserIdentifier, host.Clock.GetUtcNow().UtcDateTime, text)]);
        using var client = host.Client();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/whatsapp") { Content = new ByteArrayContent(body) };
        request.Headers.Add("X-Hub-Signature-256", MetaWebhook.Sign(body));
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static byte[] SmallPng(int seed)
    {
        using var bitmap = new SKBitmap(64, 48);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor((byte)(40 + seed * 30), 80, 120));
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private static byte[] SmallJpeg()
    {
        using var bitmap = new SKBitmap(64, 48);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(120, 60, 40));
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        return encoded.ToArray();
    }

    private static byte[] LargePngOverFiveMegabytes()
    {
        using var bitmap = new SKBitmap(1600, 1100, SKColorType.Rgba8888, SKAlphaType.Opaque);
        var pixels = new byte[1600 * 1100 * 4];
        new Random(42).NextBytes(pixels);
        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private sealed class NeutralSupportChannel : ISupportRequestChannel
    {
        public static NeutralSupportChannel Creating(Guid id, string key) => new() { NextResult = _ => Result.Success(new SupportRequestCreatedResponse(id, key)) };

        public AssistantCapabilityReference Offered { get; set; } = SupportCapability;
        public List<SupportRequestCreationRequest> CreatedRequests { get; } = [];
        public Func<SupportRequestCreationRequest, Result<SupportRequestCreatedResponse>> NextResult { get; set; } =
            _ => Result.Failure<SupportRequestCreatedResponse>(Error.Conflict("Test.Support.NotExpected", "Not expected."));

        public Task<SupportRequestAccess> FindAccessAsync(Guid requesterUserId, CancellationToken cancellationToken) =>
            Task.FromResult(new SupportRequestAccess(
                SupportRequestChannelAvailability.Available,
                true,
                Offered,
                new SupportRequestLimits(5, 5 * 1024 * 1024, 120, 4000)));

        /// <summary>What happens between the owner creating the request and the channel answering it (AB-350).</summary>
        public Func<Task>? OnCreate { get; set; }

        public async Task<Result<SupportRequestCreatedResponse>> CreateAsync(SupportRequestCreationRequest request, CancellationToken cancellationToken)
        {
            CreatedRequests.Add(request);
            if (OnCreate is { } between) await between();
            return NextResult(request);
        }
    }
}
