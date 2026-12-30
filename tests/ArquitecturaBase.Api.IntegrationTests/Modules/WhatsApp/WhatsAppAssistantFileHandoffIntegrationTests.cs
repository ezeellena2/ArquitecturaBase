using System.Net;
using System.Security.Cryptography;
using System.Text;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

// AB-352 with PostgreSQL and the real inbox of the forms module: a document or a spreadsheet that comes with «pasame con una persona» goes to
// «Documentos recibidos» without a deadline when the conversation goes to a person, once although the dispatch is retried, and is not registered
// when the assistant answers something else. The engine is the scenario's double, so its proposals are not authentic and the inbox leaves the
// file unclassified; what it keeps of an authentic one is tested with the inbox.
[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppAssistantFileHandoffIntegrationTests(ApiFactory factory)
{
    private const string Handoff = "Te paso con una persona del equipo.";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly StructuredDocumentReading Reading = new(StructuredDocumentReadability.Readable, null, "es", "Transferencia $ 150.000", false);

    [Theory]
    [InlineData(false, "first")]
    [InlineData(false, "second")]
    [InlineData(false, "none")]
    [InlineData(true, "first")]
    [InlineData(true, "second")]
    [InlineData(true, "none")]
    public async Task The_file_of_a_conversation_that_goes_to_a_person_is_in_the_inbox_once_although_the_dispatch_is_retried(bool sheet, string load)
    {
        var inbox = new Interruption { Pending = true };
        await using var host = await CreateAsync(inbox);
        var (person, message, operation) = await InterpretAsync(host, sheet, "Cargá esto y pasame con una persona");
        var outcome = Outcome(operation, sheet, load, Requested);

        // The first attempt registers the file and stops before it saves anything of the conversation.
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.CompleteOutcomeAsync(person.ContactId, outcome, Ct));
        Assert.Equal((WhatsAppConversationMode.Assistant, false), await StateAsync(host, person));
        await host.CompleteOutcomeAsync(person.ContactId, outcome, Ct);

        var kept = Assert.Single(await KeptAsync(host, message));
        Assert.Equal(("Unclassified", "unknown", (DateTime?)null, person.RecipientId),
            (kept.State, kept.ReasonCode, kept.ReplyExpiresAtUtc, kept.SenderUserId));
        Assert.NotNull(kept.StorageKey);
        Assert.Equal((WhatsAppConversationMode.Manual, true), await StateAsync(host, person));
        Assert.Equal([Handoff], await SentAsync(host, person));
    }

    // No published form reads documents, so nobody can load one, but their document is read because they build forms: it is not kept.
    [Theory]
    [InlineData("first")]
    [InlineData("second")]
    [InlineData("none")]
    public async Task The_document_of_someone_who_builds_forms_and_cannot_load_files_is_not_in_the_inbox(string load)
    {
        await using var host = await CreateAsync(new Interruption { Loading = StructuredDocumentLoading.None });
        var (person, message, operation) = await InterpretAsync(host, sheet: false, "Cargá esto y pasame con una persona", builds: true);

        await host.CompleteOutcomeAsync(person.ContactId, Outcome(operation, false, load, Requested), Ct);

        Assert.Empty(await KeptAsync(host, message));
        Assert.Equal((WhatsAppConversationMode.Manual, true), await StateAsync(host, person));
        Assert.Equal([Handoff], await SentAsync(host, person));
    }

    // Nothing of it was registered, so the same file sent again is a first one: alone, with its load proposed or with nothing
    // proposed, it waits for its person and is answered.
    [Theory]
    [InlineData(false, "alone")]
    [InlineData(false, "nothing")]
    [InlineData(true, "alone")]
    [InlineData(true, "nothing")]
    public async Task A_file_whose_turn_answered_something_else_is_not_registered_and_the_same_one_sent_again_is(bool sheet, string load)
    {
        await using var host = await CreateAsync(new Interruption());
        var (person, message, operation) = await InterpretAsync(host, sheet, "Cargá esto. ¿A qué hora abren?");

        await host.CompleteOutcomeAsync(person.ContactId, Outcome(operation, sheet, "first", new("exactText", "own", Guid.NewGuid(), "Un caso borrado", "Lo pidió.",
            "No sale.", null, null, null)), Ct);

        Assert.Empty(await KeptAsync(host, message));
        Assert.Equal((WhatsAppConversationMode.Assistant, false), await StateAsync(host, person));
        Assert.Equal(["¿Me contás un poco más sobre qué necesitás saber?"], await SentAsync(host, person));

        var (again, second) = await ReceiveAndInterpretAsync(host, person, sheet, null);
        await host.CompleteOutcomeAsync(person.ContactId, Outcome(second, sheet, load, Requested), Ct);

        Assert.NotNull(Assert.Single(await KeptAsync(host, again)).ReplyExpiresAtUtc);
        var sent = await SentAsync(host, person);
        Assert.Equal((2, "Listo, lo dejé para que lo revise el equipo. Si hace falta, te escriben por acá."), (sent.Count, sent[^1]));
    }

    private static readonly WhatsAppAssistantReplyPayload Requested = new("handoff", "fallback", null, null, "Pide una persona.", null, null, "requested", null);

    private static AssistantOperationResponse Outcome(AssistantOperationRequest operation, bool sheet, string load, WhatsAppAssistantReplyPayload reply)
    {
        var turn = Guid.NewGuid();
        var file = new AssistantObservedProposal(turn, Guid.NewGuid(), sheet ? WhatsAppAssistantSpreadsheetPolicy.ProposeRows : WhatsAppAssistantDocumentPolicy.ProposeEntry,
            new LoadPayload(), sheet ? AssistantCapabilityRole.SpreadsheetRows : AssistantCapabilityRole.DocumentEntry);
        var answer = new AssistantObservedProposal(turn, Guid.NewGuid(), new("whatsapp.reply", 2), reply, AssistantCapabilityRole.None);
        AssistantObservedProposal[] proposals = load switch { "first" => [file, answer], "second" => [answer, file], "alone" => [file], "nothing" => [], _ => [answer] };
        return new(operation.RequestId, "completed", proposals.FirstOrDefault(), new("http-fixture", 1, "http-fixture", 1, operation.OccurredAtUtc, operation.Context.ChannelId), null)
            { Proposals = proposals };
    }

    private sealed record LoadPayload : AssistantCapabilityPayload;

    private static async Task<(WhatsAppAssistantContact Person, WhatsAppMessage Message, AssistantOperationRequest Operation)> InterpretAsync(WhatsAppAssistantScenario host,
        bool sheet, string caption, bool builds = false)
    {
        await host.InTransactionAsync(services =>
        {
            var agent = WhatsAppAssistantAgent.Create("es");
            var saved = agent.Update(new("Asistente", "Soy el asistente.", "Cercano.", "Responde consultas.", "No inventa datos.", new(Handoff, null)), [],
                WhatsAppAssistantAgentLimits.DefaultLimits);
            Assert.True(saved.IsSuccess);
            services.GetRequiredService<ApplicationDbContext>().Add(agent);
            return Task.FromResult(true);
        }, Ct);
        var person = await host.ContactAsync(Ct, automatic: true);
        if (builds)
            await host.InTransactionAsync(async services =>
            {
                var role = "assistant-builder-" + Guid.NewGuid().ToString("N");
                await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, ["formrecords.create", "formtemplates.read", "formtemplates.manage"], Ct);
                await services.GetRequiredService<IUserRepository>().SetRolesAsync(person.RecipientId, [role], Ct);
                return true;
            }, Ct);
        host.Clock.Advance(TimeSpan.FromMinutes(11));
        var (message, operation) = await ReceiveAndInterpretAsync(host, person, sheet, caption);
        return (person, message, operation);
    }

    // The file arrives signed, is downloaded (and a document read) and interpreted with its text, once the person stops writing.
    private static async Task<(WhatsAppMessage Message, AssistantOperationRequest Operation)> ReceiveAndInterpretAsync(WhatsAppAssistantScenario host,
        WhatsAppAssistantContact person, bool sheet, string? caption)
    {
        host.Operations.AllowSubmit = true;
        host.Clock.Advance(TimeSpan.FromMinutes(11));
        var probe = (WhatsAppDocumentProbe)host.Host.Services.GetRequiredService<IWhatsAppMediaClient>();
        probe.Bytes = sheet ? Encoding.UTF8.GetBytes("Cliente,Importe\nFerretería Norte,95000\nKiosco Sur,12500\n") : WhatsAppAssistantDocumentIntegrationTests.Pdf();
        var contact = await ContactRowAsync(host, person);
        var waMessageId = MetaWebhook.UniqueWaMessageId();
        var body = MetaWebhook.Build(contacts: [MetaWebhook.Contact(contact.WaId, contact.UserIdentifier, contact.ProfileName)],
            messages: [MetaWebhook.Document(waMessageId, contact.WaId, contact.UserIdentifier, host.Clock.GetUtcNow().UtcDateTime, sheet ? "planilla.csv" : "comprobante.pdf",
                sheet ? "text/csv" : "application/pdf", caption, sha256: Convert.ToBase64String(SHA256.HashData(probe.Bytes)))]);
        using var client = host.Client();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/whatsapp") { Content = new ByteArrayContent(body) };
        request.Headers.Add("X-Hub-Signature-256", MetaWebhook.Sign(body));
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        host.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstLimit);
        await ProcessAsync(host);
        if (!sheet)
        {
            var reading = host.Operations.SubmitRequests.Last(item => item.Document is not null);
            host.Operations.Complete(new AssistantOperationResponse(reading.RequestId, "completed", null, null, null) { DocumentReading = Reading });
            await ProcessAsync(host);
        }
        var message = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().AsNoTracking()
            .SingleAsync(row => row.WaMessageId == waMessageId, Ct));
        var operation = host.Operations.SubmitRequests.Last(item => item.Document is null);
        Assert.NotNull(operation.Attachment);
        return (message, operation);
    }

    private static Task ProcessAsync(WhatsAppAssistantScenario host) =>
        host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);

    // The inbox belongs to another module, so what it kept is read from its table.
    private static Task<List<KeptFile>> KeptAsync(WhatsAppAssistantScenario host, WhatsAppMessage message) => host.ScopeAsync(services =>
    {
        var source = message.Id.ToString("N");
        return services.GetRequiredService<ApplicationDbContext>().Database.SqlQuery<KeptFile>($"""
            SELECT "State", "ReasonCode", "ReplyExpiresAtUtc", "SenderUserId", "StorageKey" FROM "FormReceivedDocuments" WHERE "SourceId" = {source}
            """).ToListAsync(Ct);
    });

    private sealed record KeptFile(string State, string? ReasonCode, DateTime? ReplyExpiresAtUtc, Guid? SenderUserId, string? StorageKey);

    private static Task<WhatsAppContact> ContactRowAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact person) => host.ScopeAsync(services =>
        services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().AsNoTracking().SingleAsync(row => row.Id == person.ContactId, Ct));

    private static async Task<(WhatsAppConversationMode, bool)> StateAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact person)
    {
        var contact = await ContactRowAsync(host, person);
        return (contact.Mode, contact.NeedsPerson);
    }

    private static Task<List<string?>> SentAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact person) => host.ScopeAsync(services =>
        services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>().AsNoTracking().Where(row => row.ContactId == person.ContactId)
            .OrderBy(row => row.RequestedAtUtc).Select(row => row.Body).ToListAsync(Ct));

    private Task<WhatsAppAssistantScenario> CreateAsync(Interruption interruption) =>
        WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            var probe = new WhatsAppDocumentProbe();
            services.Replace(ServiceDescriptor.Singleton<IPrivateFileStore>(probe));
            services.Replace(ServiceDescriptor.Singleton<IWhatsAppMediaClient>(probe));
            var documents = services.Last(item => item.ServiceType == typeof(IStructuredDocumentChannel)).ImplementationType!;
            var rows = services.Last(item => item.ServiceType == typeof(IStructuredDocumentRowsChannel)).ImplementationType!;
            services.Replace(ServiceDescriptor.Scoped<IStructuredDocumentChannel>(provider =>
                new DocumentInbox((IStructuredDocumentChannel)ActivatorUtilities.CreateInstance(provider, documents), interruption)));
            services.Replace(ServiceDescriptor.Scoped<IStructuredDocumentRowsChannel>(provider =>
                new RowsInbox((IStructuredDocumentRowsChannel)ActivatorUtilities.CreateInstance(provider, rows), interruption)));
        }));

    // The attempt that stops once the inbox saved the file, before the channel saves anything.
    private sealed class Interruption
    {
        public bool Pending { get; set; }
        public StructuredDocumentLoading Loading { get; init; } = new(true, true);

        public void AfterRegistering()
        {
            if (!Pending) return;
            Pending = false;
            throw new InvalidOperationException("The attempt stopped after the inbox registered the file.");
        }
    }

    // The real inbox. This scenario has no published form with its reading on, so only who can load is answered here.
    private sealed class DocumentInbox(IStructuredDocumentChannel inner, Interruption interruption) : IStructuredDocumentChannel
    {
        public Task<StructuredDocumentLoading> FindLoadingAsync(Guid personUserId, CancellationToken cancellationToken) =>
            Task.FromResult(interruption.Loading);

        public async Task<StructuredDocumentRegistration> RegisterAsync(StructuredDocumentRegistrationRequest request, CancellationToken cancellationToken)
        {
            var reply = await inner.RegisterAsync(request, cancellationToken);
            interruption.AfterRegistering();
            return reply;
        }

        public Task<StructuredDocumentSendPreparation> PrepareSendAsync(StructuredDocumentSendRequest request, CancellationToken cancellationToken) =>
            inner.PrepareSendAsync(request, cancellationToken);

        public Task<StructuredDocumentChoiceState> ChooseOtherAsync(StructuredDocumentChoiceRequest request, CancellationToken cancellationToken) =>
            inner.ChooseOtherAsync(request, cancellationToken);
    }

    private sealed class RowsInbox(IStructuredDocumentRowsChannel inner, Interruption interruption) : IStructuredDocumentRowsChannel
    {
        public async Task<StructuredDocumentRowsRegistration> RegisterRowsAsync(StructuredDocumentRowsRegistrationRequest request, CancellationToken cancellationToken)
        {
            var reply = await inner.RegisterRowsAsync(request, cancellationToken);
            interruption.AfterRegistering();
            return reply;
        }

        public Task<StructuredDocumentRowsRegistration> RecognizeRowsAsync(StructuredDocumentRowsRegistrationRequest request, CancellationToken cancellationToken) =>
            inner.RecognizeRowsAsync(request, cancellationToken);
    }
}
