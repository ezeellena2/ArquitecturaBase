using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>
/// AB-352: the file of a message whose turn closes with something else. When the conversation goes to a person, the document or the
/// spreadsheet goes to the inbox for the team, without a deadline, wherever its proposal came and also without one; when it stays with the
/// assistant, nothing is registered, so the person can send it again.
/// </summary>
public sealed class WhatsAppAssistantFileHandoffTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Guid Hours = Guid.Parse("018f0000-0000-7000-8000-000000000401");
    private static readonly AssistantCapabilityReference Reply = new(WhatsAppAssistantAgentCapabilitySource.ReplyId, 2);
    private static readonly AssistantCapabilityReference Missing = new("forms.missing-request.propose", 1);
    private static readonly StructuredDocumentReading Reading = new(StructuredDocumentReadability.Readable, null, "es", "Transferencia $ 150.000", false);

    private sealed record Arranged(WhatsAppAssistantSuggestionFixture Host, WhatsAppAssistantDocumentTests.Documents Documents, RowsChannel Rows,
        WhatsAppAssistantTerminalFixture Owner, WhatsAppAssistantDispatchService Dispatch, WhatsAppMessage Message, bool Sheet,
        FakeLogger<WhatsAppAssistantDispatchService> Log)
    {
        public int Registered => Documents.Registrations.Count + Rows.Registrations.Count;
        public IEnumerable<FakeLogRecord> Warnings => Log.Collector.GetSnapshot().Where(record => record.Level >= LogLevel.Warning);
    }

    [Theory]
    [InlineData(false, "first")]
    [InlineData(false, "second")]
    [InlineData(false, "none")]
    [InlineData(true, "first")]
    [InlineData(true, "second")]
    [InlineData(true, "none")]
    public async Task A_conversation_that_goes_to_a_person_leaves_its_file_for_the_team_without_a_deadline(bool sheet, string load)
    {
        var a = await ArrangeAsync(sheet);

        await CompleteAsync(a, With(a, load, Requested));

        AssertKeptForTheTeam(a, load == "none" ? null : a.Host.Assistant.Outcome.Value.Proposals.Single(proposal => proposal.Payload is LoadPayload).Id);
        AssertHandedOff(a, "requested");
        Assert.Equal("Te paso con una persona del equipo.", Assert.Single(a.Host.Conversation.Outgoing).Body);
    }

    // What counts is that the conversation goes to a person, not which proposal took it there.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_blocked_topic_and_the_daily_limit_leave_the_file_for_the_team_too(bool sheet)
    {
        var blocked = await ArrangeAsync(sheet);
        await CompleteAsync(blocked, With(blocked, "first", Requested with { HandoffReasonCode = "blockedTopic" }));
        AssertKeptForTheTeam(blocked, blocked.Host.Assistant.Outcome.Value.Proposals[0].Id);
        AssertHandedOff(blocked, "blockedTopic");

        var limited = await ArrangeAsync(sheet, Agent() with { Limits = WhatsAppAssistantAgentLimits.DefaultLimits with { DailyReplyLimit = 0 } });
        await CompleteAsync(limited, With(limited, "none", ExactHours));
        AssertKeptForTheTeam(limited, null);
        AssertHandedOff(limited, "dailyReplyLimit");
    }

    [Theory]
    [InlineData(false, "first")]
    [InlineData(false, "second")]
    [InlineData(true, "first")]
    [InlineData(true, "second")]
    public async Task An_answer_that_stays_with_the_assistant_registers_nothing_of_the_file(bool sheet, string load)
    {
        var a = await ArrangeAsync(sheet);

        await CompleteAsync(a, With(a, load, ExactHours));

        Assert.Equal(0, a.Registered);
        AssertStays(a, "¿Me contás un poco más sobre qué necesitás saber?");
    }

    // With Derivar off, asking for a person passes nothing on.
    [Theory]
    [InlineData(false, "first")]
    [InlineData(false, "none")]
    [InlineData(true, "first")]
    [InlineData(true, "none")]
    public async Task With_handoff_turned_off_asking_for_a_person_registers_nothing_of_the_file(bool sheet, string load)
    {
        var a = await ArrangeAsync(sheet, WithoutHandoff());

        await CompleteAsync(a, With(a, load, Requested));

        Assert.Equal(0, a.Registered);
        Assert.Equal((WhatsAppConversationMode.Assistant, false), (a.Host.Context.Contact.Mode, a.Host.Context.Contact.NeedsPerson));
        Assert.Single(a.Host.Conversation.Outgoing);
    }

    // The missing form is noted with its own notice; when another answer goes out, neither is said nor noted.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_missing_form_is_not_noted_when_another_answer_goes_out(bool handsOff)
    {
        var a = await ArrangeAsync(sheet: false);

        await CompleteAsync(a, [(Missing, new LoadPayload()), (Reply, handsOff ? Requested : ExactHours)]);

        Assert.Equal(0, a.Owner.MissingCalls);
    }

    // A file of someone who could not load it in this turn, or replaced by a newer message, stays as it was.
    [Theory]
    [InlineData(false, "permission")]
    [InlineData(true, "permission")]
    [InlineData(false, "newer")]
    [InlineData(true, "newer")]
    public async Task A_file_its_person_could_not_load_or_of_a_replaced_message_is_not_kept(bool sheet, string what)
    {
        var a = await ArrangeAsync(sheet);
        var requestId = (await a.Dispatch.PrepareAsync(a.Host.Context.Contact.Id, Ct)).Value!.RequestId;
        if (what == "newer") a.Host.Reader.Source = a.Host.Reader.Source! with { Id = Guid.CreateVersion7() };
        else
        {
            var reference = a.Host.Reader.Reference!;
            var context = WhatsAppAssistantSuggestionPolicy.Context(reference);
            a.Host.Reader.Reference = reference with
            {
                ContextJson = JsonSerializer.Serialize(context with
                {
                    AllowedCapabilities = [.. context.AllowedCapabilities.Where(capability => !capability.Id.StartsWith("forms.documents.", StringComparison.Ordinal))],
                }, JsonSerializerOptions.Web),
            };
        }

        await CompleteAsync(a, With(a, "none", Requested), requestId);

        Assert.Equal(0, a.Registered);
    }

    // A turn with a text offers the document's proposal to whoever had it read, also to who only builds forms or asks for support: whether
    // its person can load files is asked when it is kept. The conversation goes to a person all the same.
    [Theory]
    [InlineData("first")]
    [InlineData("second")]
    [InlineData("none")]
    public async Task A_document_of_someone_who_cannot_load_files_is_not_kept_and_the_conversation_goes_to_a_person(string load)
    {
        var a = await ArrangeAsync(sheet: false);
        a.Documents.Loading = new(true, false);

        await CompleteAsync(a, With(a, load, Requested));

        Assert.Equal(0, a.Registered);
        Assert.Empty(a.Warnings);
        AssertHandedOff(a, "requested");
    }

    // An operator who took the conversation, a number linked again or a message out of its window, once the answer was prepared.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_file_whose_request_stopped_being_current_before_it_was_kept_is_not_kept(bool sheet)
    {
        var a = await ArrangeAsync(sheet);
        var requestId = (await a.Dispatch.PrepareAsync(a.Host.Context.Contact.Id, Ct)).Value!.RequestId;
        a.Host.Reader.CurrentContext = false;

        await CompleteAsync(a, With(a, "first", Requested), requestId);

        Assert.Equal(0, a.Registered);
    }

    // What the inbox could not take leaves a trace, without the person, the file's name or what was read; the conversation goes to a person.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_file_the_inbox_could_not_keep_is_logged_and_the_conversation_goes_to_a_person(bool sheet)
    {
        var a = await ArrangeAsync(sheet);
        a.Documents.Registration = new(null, StructuredDocumentReplyKind.Unavailable);
        a.Rows.Registration = new(StructuredDocumentReplyKind.Unavailable);

        await CompleteAsync(a, With(a, "first", Requested));

        Assert.Equal(1, a.Registered);
        AssertHandedOff(a, "requested");
        var warning = Assert.Single(a.Warnings);
        Assert.Equal("The file of a WhatsApp conversation handed to a person could not be kept in the inbox", warning.Message);
        Assert.DoesNotContain(warning.StructuredState!, value => value.Key != "{OriginalFormat}");
    }

    private static void AssertKeptForTheTeam(Arranged a, Guid? proposalId)
    {
        var source = a.Message.Id.ToString("N");
        if (a.Sheet)
        {
            var request = Assert.Single(a.Rows.Registrations);
            Assert.Equal((source, (DateTime?)null, proposalId, a.Host.Context.Subject.Id), (request.SourceId, request.ReplyExpiresAtUtc, request.Proposal?.Id, request.SenderUserId));
            Assert.Empty(a.Documents.Registrations);
        }
        else
        {
            var request = Assert.Single(a.Documents.Registrations);
            Assert.Equal((source, (DateTime?)null, proposalId, a.Host.Context.Subject.Id), (request.SourceId, request.ReplyExpiresAtUtc, request.Proposal?.Id, request.SenderUserId));
            Assert.Equal(Reading, request.Reading);
            Assert.Empty(a.Rows.Registrations);
        }
        Assert.Empty(a.Documents.Sends);
        Assert.Empty(a.Warnings);
    }

    private static void AssertHandedOff(Arranged a, string code)
    {
        var contact = a.Host.Context.Contact;
        Assert.Equal((WhatsAppConversationMode.Manual, true, code), (contact.Mode, contact.NeedsPerson, contact.HandoffReasonCode));
        Assert.True(Assert.Single(a.Host.Conversation.Outgoing).IsAssistantHandoff);
    }

    private static void AssertStays(Arranged a, string body)
    {
        Assert.Equal((WhatsAppConversationMode.Assistant, false), (a.Host.Context.Contact.Mode, a.Host.Context.Contact.NeedsPerson));
        Assert.Equal(body, Assert.Single(a.Host.Conversation.Outgoing).Body);
    }

    private static (AssistantCapabilityReference, AssistantCapabilityPayload)[] With(Arranged a, string load, WhatsAppAssistantReplyPayload reply)
    {
        (AssistantCapabilityReference, AssistantCapabilityPayload) file =
            (a.Sheet ? WhatsAppAssistantSpreadsheetPolicy.ProposeRows : WhatsAppAssistantDocumentPolicy.ProposeEntry, new LoadPayload());
        return load switch { "first" => [file, (Reply, reply)], "second" => [(Reply, reply), file], _ => [(Reply, reply)] };
    }

    private static async Task CompleteAsync(Arranged a, (AssistantCapabilityReference Capability, AssistantCapabilityPayload Payload)[] selected, Guid? pending = null)
    {
        var requestId = pending ?? (await a.Dispatch.PrepareAsync(a.Host.Context.Contact.Id, Ct)).Value!.RequestId;
        var turn = Guid.NewGuid();
        AssistantObservedProposal[] proposals = [.. selected.Select(item => new AssistantObservedProposal(turn, Guid.NewGuid(), item.Capability, item.Payload))];
        var outcome = new AssistantOperationResponse(requestId, "completed", proposals[0],
            new("qualified-text", 1, "capabilities-v1", 1, a.Host.Context.Clock.GetUtcNow().UtcDateTime, "whatsapp-assistant"), null) { Proposals = proposals };
        a.Host.Assistant.Outcome = outcome;
        Assert.True((await a.Dispatch.CompleteAsync(a.Host.Context.Contact.Id, requestId, outcome, Ct)).IsSuccess);
    }

    private static async Task<Arranged> ArrangeAsync(bool sheet, WhatsAppAssistantAgentRow? agent = null)
    {
        var host = await WhatsAppAssistantSuggestionFixture.ReadyAsync();
        host.Requests.Rows.Clear();
        host.Reader.Reference = null;
        host.Conversation.Outgoing.Clear();
        host.Context.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        host.Agents.Agent = host.Context.Agents.Agent = agent ?? Agent();
        var documents = new WhatsAppAssistantDocumentTests.Documents(host.UnitOfWork) { Registration = new(Guid.NewGuid(), StructuredDocumentReplyKind.Unknown) };
        var rows = new RowsChannel(host.UnitOfWork);
        var owner = new WhatsAppAssistantTerminalFixture();
        var sending = WhatsAppAssistantAcceptanceFixture.CreateSending(host);
        var automatic = new WhatsAppAssistantAutomaticPolicy(WhatsAppAssistantAcceptanceFixture.Create(host, sending), host.Reader, host.Context.Clock, host.Conversation,
            host.Messages, new(owner, owner, owner, host.Reader, WhatsAppAssistantAcceptanceFixture.CreateDocuments(host, documents, sending),
                WhatsAppAssistantAcceptanceFixture.CreateSpreadsheets(host, documents, sending, rows), WhatsAppAssistantAcceptanceFixture.CreateLoads(host, sending)),
            new(host.Reader, host.Agents, host.Context.Clock), WhatsAppAssistantAcceptanceFixture.CreateReply(host));
        var log = new FakeLogger<WhatsAppAssistantDispatchService>();
        var dispatch = new WhatsAppAssistantDispatchService(host.Context.Policy, new(host.Reader, host.Assistant, host.Forms, host.Context.Clock, host.Presentation),
            host.Reader, host.Requests, host.Conversation, host.UnitOfWork, automatic, log);
        const string caption = "Cargá esto y pasame con una persona";
        var now = host.Context.Clock.GetUtcNow().UtcDateTime;
        var kind = sheet ? WhatsAppMessageKind.Spreadsheet : WhatsAppMessageKind.ReceivedDocument;
        var message = WhatsAppMessage.Inbound(host.Context.Contact.Id, "wamid." + Guid.NewGuid().ToString("N"), kind, caption, null, now);
        host.Messages.Messages.Add(message);
        var source = new WhatsAppAssistantSourceRow(message.Id, host.Context.Contact.Id, caption, now, now.AddDays(90))
            { WaMessageId = message.WaMessageId, Kind = kind, State = WhatsAppAssistantSourceState.Ready };
        if (sheet)
            source = source with
            {
                Spreadsheet = new(message.Id, $"whatsapp/documents/{message.Id:N}.csv", "cobranzas.csv", 27, new string('b', 64), now.AddDays(30), JsonSerializer.Serialize(
                    new StructuredSpreadsheet("cobranzas.csv", StructuredSpreadsheetKind.Csv, "text/csv", 27, new string('b', 64), "Hoja1", 3, 3, []) { DataRowCount = 2 },
                    JsonSerializerOptions.Web)),
            };
        else
        {
            var row = new WhatsAppAssistantDocumentRow(message.Id, $"whatsapp/documents/{message.Id:N}.pdf", "comprobante.pdf", 2048, new string('d', 64), 2,
                now.AddDays(90), WhatsAppReceivedDocumentReadingPolicy.SerializeReading(Reading)) { ReceivedAtUtc = now };
            host.Reader.Documents[message.Id] = row;
            source = source with { Document = row };
        }
        host.Reader.Source = source;
        host.Context.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstQuiet);
        return new(host, documents, rows, owner, dispatch, message, sheet, log);
    }

    private static readonly WhatsAppAssistantReplyPayload Requested = new("handoff", "fallback", null, null, "Pide una persona.", null, null,
        WhatsAppAssistantReplyPayload.Requested, null);
    private static readonly WhatsAppAssistantReplyPayload ExactHours = new("exactText", "own", Hours, "Pregunta por el horario", "Pregunta el horario.",
        "Abrimos de 9 a 18.", null, null, null);

    private static WhatsAppAssistantAgentRow Agent() => new(1, "es",
        new("Asistente", "Soy el asistente del negocio.", "Cercano.", "Responde consultas.", "No da precios.", new("Te paso con una persona del equipo.", null)),
        [new(Hours, "Pregunta por el horario", WhatsAppAssistantInputType.Any, true, new(WhatsAppAssistantActionKind.ExactText, Text: new("Abrimos de 9 a 18.", null)))],
        WhatsAppAssistantAgentLimits.DefaultLimits);

    private static WhatsAppAssistantAgentRow WithoutHandoff() => Agent() with
    {
        Limits = WhatsAppAssistantAgentLimits.DefaultLimits with
        {
            AllowedActions = [.. WhatsAppAssistantAgentLimits.DefaultLimits.AllowedActions.Where(action => action != WhatsAppAssistantActionKind.Handoff)],
        },
    };

    private sealed record LoadPayload : AssistantCapabilityPayload;

    // The inbox's rows port, called outside any transaction of the channel.
    private sealed class RowsChannel(FakeUnitOfWork transaction) : IStructuredDocumentRowsChannel
    {
        public List<StructuredDocumentRowsRegistrationRequest> Registrations { get; } = [];
        public StructuredDocumentRowsRegistration Registration { get; set; } = new(StructuredDocumentReplyKind.Unknown) { DocumentId = Guid.NewGuid() };

        public Task<StructuredDocumentRowsRegistration> RegisterRowsAsync(StructuredDocumentRowsRegistrationRequest request, CancellationToken cancellationToken)
        {
            Assert.False(transaction.InTransaction);
            Registrations.Add(request);
            return Task.FromResult(Registration);
        }

        public Task<StructuredDocumentRowsRegistration> RecognizeRowsAsync(StructuredDocumentRowsRegistrationRequest request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Nothing is recognized when the conversation goes to a person.");
    }
}
