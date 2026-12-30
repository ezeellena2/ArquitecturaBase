using System.Text.Json;
using ArquitecturaBase.Application.Channels;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using Microsoft.Extensions.Time.Testing;
using Turn = ArquitecturaBase.Application.Models.Assistant.AssistantConversationTurn;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

// VC1-A (task 29): the notice of the loads of a spreadsheet, the footer of a load, «Por qué lo propuso» and the loading turn's capabilities.
public sealed class WhatsAppSpreadsheetLoadTests
{
    private static readonly AssistantCapabilityReference[] ExpectedRows =
        [new("forms.documents.candidates", 1), new("forms.documents.propose-rows", 1)];
    private static readonly StructuredDocumentFormChoice Collections = new(Guid.NewGuid(), Guid.NewGuid(), "Cobranzas");
    private static readonly StructuredDocumentFormChoice Expenses = new(Guid.NewGuid(), Guid.NewGuid(), "Gastos");
    private static readonly DateTime Day = new(2026, 11, 10, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void The_notice_names_the_form_the_first_loads_a_repeated_row_and_the_ones_for_the_team()
    {
        var registration = Rows(Load(2, 1), Load(3, 2), Load(4, 3), Row(5, StructuredDocumentRowKind.OverLimit, Collections),
            Row(6, StructuredDocumentRowKind.Repeated, Collections) with { Duplicate = new(new DateTime(2026, 11, 10, 15, 0, 0, DateTimeKind.Utc), "COB-000012") },
            Row(7, StructuredDocumentRowKind.Unmatched), Row(8, StructuredDocumentRowKind.NotSendable, Collections));

        Assert.Equal("Recibí una planilla con 7 filas de «Cobranzas». Te preparé un formulario para cada una de las 3 primeras: revisalos y confirmalos. "
            + "La fila 6 ya se cargó el 10/11/2026 en COB-000012: no la cargo de nuevo. Las otras 3 se las pasé a una persona del equipo.",
            WhatsAppAssistantSpreadsheetPolicy.Notice(registration, "UTC", "es"));
        Assert.Equal("I got a spreadsheet with 7 rows of “Cobranzas”. I prepared a form for each of the first 3: check them and confirm them. "
            + "Row 6 was already loaded on 11/10/2026 in COB-000012: I won't load it again. I passed the other 3 to a person on the team.",
            WhatsAppAssistantSpreadsheetPolicy.Notice(registration, "UTC", "en"));
    }

    [Fact]
    public void Rows_of_two_forms_say_only_how_many_and_the_variants_follow_what_went()
    {
        Assert.Equal("Recibí una planilla con 3 filas. Te preparé un formulario por cada una: revisalos y confirmalos. La otra se la pasé a una persona del equipo.",
            WhatsAppAssistantSpreadsheetPolicy.Notice(Rows(Load(2, 1), Load(3, 2) with { Form = Expenses }, Row(4, StructuredDocumentRowKind.Unseen)), "UTC", "es"));
        Assert.Equal("Recibí una planilla con 1 fila de «Cobranzas». Te preparé el formulario: revisalo y confirmalo.",
            WhatsAppAssistantSpreadsheetPolicy.Notice(Rows(Load(2, 1)), "UTC", "es"));
        Assert.Equal("I got a spreadsheet with 1 row of “Cobranzas”. I prepared the form: check it and confirm it.",
            WhatsAppAssistantSpreadsheetPolicy.Notice(Rows(Load(2, 1)), "UTC", "en"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Spreadsheet_loads_lock_distinct_forms_in_one_order_and_keep_the_spreadsheet_order(bool reverse)
    {
        var host = await WhatsAppAssistantSuggestionFixture.ReadyAsync();
        var contact = host.Context.Contact;
        var now = host.Context.Clock.GetUtcNow().UtcDateTime;
        contact.ChangeMode(WhatsAppConversationMode.Assistant, null, now);
        var captured = await host.Context.Policy.CaptureAsync(contact, null, Ct);
        Assert.True(captured.IsSuccess);
        var row = WhatsAppAssistantRequest.Create(Guid.NewGuid(), contact.Id, host.SourceId, host.Context.Subject.Id,
            host.Context.Subject.Id, WhatsAppAssistantRequestKind.Automatic, contact.ModeRevision, contact.LinkRevision,
            JsonSerializer.Serialize(captured.Value.Context, JsonSerializerOptions.Web), now, now.AddHours(1));
        Assert.True(row.CarryAttachment(host.SourceId));

        var prefill = host.Forms.Prefill.Value;
        var first = prefill.Form with { DefinitionId = new Guid("00000000-0000-0000-0000-000000000001") };
        var second = prefill.Form with { DefinitionId = new Guid("00000000-0000-0000-0000-000000000002"), VersionId = Guid.NewGuid() };
        host.Forms.OfferedForms = [first, second];
        StructuredFormSelectionRow[] forms = reverse ? [second, first, second] : [first, second, first];
        var sending = WhatsAppAssistantAcceptanceFixture.CreateSending(host);
        var acceptance = WhatsAppAssistantAcceptanceFixture.CreateLoads(host, sending);
        var proposalId = Guid.NewGuid();
        var loads = new List<WhatsAppAssistantSpreadsheetLoad>();
        foreach (var form in forms)
        {
            var values = prefill with { Form = form };
            var context = await sending.ResolveProposedAsync(contact.Id, values, null, Ct);
            Assert.True(context.IsSuccess);
            var proposal = new StructuredRecordAssistantProposal(proposalId, "forms.load", 1,
                new("qualified-model", 1, "instructions", 1, now, "whatsapp-assistant"));
            loads.Add(new(new(Guid.NewGuid(), context.Value, values, [], null, proposal, "Fila reconocida", now.AddHours(1)),
                $"Fila {loads.Count + 1}", "Prellenado"));
        }

        var terminal = new WhatsAppAssistantTerminalResponse(proposalId, "Planilla recibida", "es") { Loads = loads };
        var accepted = await host.UnitOfWork.ExecuteInTransactionAsync(ct => acceptance.AcceptAsync(contact, row, terminal, ct), CommitPolicy.OnSuccess, Ct);

        Assert.True(accepted.IsSuccess);
        Assert.Equal([("lock", first.DefinitionId), ("lock", second.DefinitionId), .. forms.Select(form => ("validate", form.DefinitionId))],
            host.Forms.SelectionOperations);
        Assert.Equal(forms.Select(form => form.DefinitionId), host.Sessions.Rows.Select(session => session.DefinitionId));
        Assert.Equal([terminal.Body, .. loads.Select(load => load.Body)], host.Conversation.Outgoing.Select(message => message.Body));
    }

    // Rule B4: each repeated row says where it is, the response it repeats or the row of the same spreadsheet it is equal to.
    [Fact]
    public void Each_repeated_row_says_where_it_is_when_rows_equal_to_others_and_rows_already_loaded_mix()
    {
        var registration = Rows(Load(2, 1) with { Sheet = "Ventas" },
            Row(3, StructuredDocumentRowKind.Repeated, Collections) with { Sheet = "Ventas", SameAs = new("Ventas", 2) },
            Row(4, StructuredDocumentRowKind.Repeated, Collections) with { Sheet = "Ventas", Duplicate = new(Day, "COB-000013") },
            Row(5, StructuredDocumentRowKind.Repeated, Collections) with { Sheet = "Ventas", Duplicate = new(Day, null) });

        Assert.Equal("Recibí una planilla con 4 filas de «Cobranzas». Te preparé el formulario: revisalo y confirmalo. La fila 3 (Ventas) es igual a la fila 2 "
            + "(Ventas): no la cargo de nuevo. La fila 4 (Ventas) ya se cargó el 10/11/2026 en COB-000013: no la cargo de nuevo. La fila 5 (Ventas) ya se cargó: "
            + "no la cargo de nuevo.", WhatsAppAssistantSpreadsheetPolicy.Notice(registration, "UTC", "es"));
        Assert.Equal("I got a spreadsheet with 4 rows of “Cobranzas”. I prepared the form: check it and confirm it. Row 3 (Ventas) is the same as row 2 (Ventas): "
            + "I won't load it again. Row 4 (Ventas) was already loaded on 11/10/2026 in COB-000013: I won't load it again. Row 5 (Ventas) was already loaded: "
            + "I won't load it again.", WhatsAppAssistantSpreadsheetPolicy.Notice(registration, "UTC", "en"));
    }

    // Decision 10: a spreadsheet alone that only loads and closes without a proposal still goes to the inbox, which offers its forms.
    [Fact]
    public void A_spreadsheet_alone_that_closes_without_a_proposal_goes_to_the_inbox_and_one_with_a_request_does_not()
    {
        var context = new AssistantChannelContext("whatsapp-assistant", Guid.NewGuid(), Guid.NewGuid(), "es", "UTC", new([], []),
            [new("forms.assistant-candidates", 1), new("forms.propose-registration", 1), new("forms.clarify-registration", 1), new("whatsapp.no-reply", 1)],
            [new("assistant_proposal", 1)]);
        var capabilities = new WhatsAppAssistantContextFixture().Capabilities;
        var alone = Reference(capabilities.ForFile(context, Turn.SpreadsheetAlone));
        var requested = Reference(capabilities.ForFile(context, Turn.SpreadsheetWithRequest));

        var terminals = new WhatsAppAssistantTerminalFixture { Capabilities = capabilities }.Policy;
        Assert.True(terminals.HandlesDocumentWithoutProposal(alone, new(alone.RequestId, "completed", null, null, null)));
        Assert.False(terminals.HandlesDocumentWithoutProposal(requested, new(requested.RequestId, "completed", null, null, null)));
    }

    private static WhatsAppAssistantReferenceRow Reference(AssistantChannelContext context) => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        context.ActorUserId, context.SubjectUserId!.Value, WhatsAppAssistantRequestKind.Automatic, 1, 1, JsonSerializer.Serialize(context, JsonSerializerOptions.Web),
        Day.AddDays(1), WhatsAppAssistantRequestState.Pending, null, null, null) { AttachmentMessageId = Guid.NewGuid() };

    [Fact]
    public void The_footer_names_the_form_within_metas_sixty_characters()
    {
        Assert.Equal("Cobranzas · prellenado", WhatsAppAssistantSpreadsheetPolicy.Footer("Cobranzas", "es"));
        Assert.Equal("Cobranzas · prefilled", WhatsAppAssistantSpreadsheetPolicy.Footer("Cobranzas", "en"));
        var footer = WhatsAppAssistantSpreadsheetPolicy.Footer(new string('a', 70), "es");
        Assert.Equal(60, footer.Length);
        Assert.EndsWith("… · prellenado", footer, StringComparison.Ordinal);
    }

    [Fact]
    public void Why_it_proposed_keeps_the_ids_and_is_read_with_the_names_of_now_each_row_in_one_place()
    {
        var registration = Rows(Load(2, 1), Load(3, 2) with { Form = Expenses }, Row(4, StructuredDocumentRowKind.OverLimit, Collections),
            Row(5, StructuredDocumentRowKind.Repeated, Collections) with { SameAs = new(null, 2) },
            Row(6, StructuredDocumentRowKind.Repeated, Collections) with { Duplicate = new(Day, "COB-000012") },
            Row(7, StructuredDocumentRowKind.Repeated, Collections) with { Duplicate = new(Day, null) }, Row(8, StructuredDocumentRowKind.Unmatched));

        var json = WhatsAppSpreadsheetRowsCodec.Serialize(registration);
        var read = WhatsAppSpreadsheetRowsCodec.Read(json, new Dictionary<Guid, string> { [Collections.DefinitionId] = "Cobranzas del mes" })!;

        Assert.Contains(Collections.DefinitionId.ToString(), json, StringComparison.Ordinal);
        Assert.Equal([("Cobranzas del mes", 5), ("Gastos", 1)], read.Recognized.Select(form => (form.Form, form.Count)));
        Assert.Equal([2, 3], read.Sent.Select(row => row.Number));
        Assert.Equal([4, 8], read.ForTeam.Select(row => row.Number));
        Assert.Equal([(5, null, 2), (6, "COB-000012", null)], read.Repeated.Select(entry => (entry.Row.Number, entry.RecordNumber, entry.SameAs?.Number)));
        Assert.Null(WhatsAppSpreadsheetRowsCodec.Serialize(Rows(Row(2, StructuredDocumentRowKind.Unmatched))));
        Assert.Null(WhatsAppSpreadsheetRowsCodec.Read("{", new Dictionary<Guid, string>()));
        Assert.Equal("""{"sheet":null,"number":2}""", JsonSerializer.Serialize(read.Sent[0], JsonSerializerOptions.Web));
    }

    [Fact]
    public void The_loading_turn_swaps_the_three_text_registrations_for_the_loading_ones_and_alone_only_loads()
    {
        var context = new AssistantChannelContext("whatsapp-assistant", Guid.NewGuid(), Guid.NewGuid(), "es", "UTC", new([], []),
            [new("forms.assistant-candidates", 1), new("forms.propose-registration", 1), new("forms.clarify-registration", 1), new("whatsapp.no-reply", 1)],
            [new("assistant_proposal", 1)]);
        var capabilities = new WhatsAppAssistantContextFixture().Capabilities;
        var agent = capabilities.ForTurn(context, Turn.Person, true);

        Assert.Equal([new("whatsapp.no-reply", 1), .. ExpectedRows],
            capabilities.ForFile(context, Turn.SpreadsheetWithRequest).AllowedCapabilities);
        var loading = capabilities.ForFile(agent, Turn.SpreadsheetWithRequest);
        Assert.DoesNotContain(new AssistantCapabilityReference("forms.assistant-candidates", 1), loading.PreloadedCapabilities!);
        Assert.Equal(ExpectedRows, loading.AllowedCapabilities.TakeLast(2));
        var alone = capabilities.ForFile(agent, Turn.SpreadsheetAlone);
        Assert.Equal(ExpectedRows, alone.AllowedCapabilities);
        Assert.Null(alone.PreloadedCapabilities);
        Assert.Equal(1, Assert.Single(alone.AllowedTerminals).Version);
    }

    // A form chosen from the «No lo reconoce» list of a spreadsheet: the continuation only loads its rows with that form fixed (a document's,
    // only the document), registers its rows through the port's recognition, and only another continuation of that question answered it.
    [Fact]
    public void A_form_chosen_for_a_spreadsheet_continues_only_loading_its_rows_with_that_form_fixed()
    {
        var context = new AssistantChannelContext("whatsapp-assistant", Guid.NewGuid(), Guid.NewGuid(), "es", "UTC", new([], []),
            [new("forms.assistant-candidates", 1), new("whatsapp.no-reply", 1)], [new("assistant_proposal", 1)]);
        var focus = Guid.NewGuid();
        var question = Guid.NewGuid();

        var capabilities = new WhatsAppAssistantContextFixture().Capabilities;
        var spreadsheet = capabilities.Focused(context, focus, spreadsheet: true);
        var document = capabilities.Focused(context, focus, spreadsheet: false);

        Assert.Equal(ExpectedRows, spreadsheet.AllowedCapabilities);
        Assert.Equal(focus, spreadsheet.FocusDefinitionId);
        Assert.True(capabilities.LoadsSpreadsheetOnly(spreadsheet));
        Assert.True(capabilities.LoadsDocumentOnly(document));
        Assert.Equal(((Guid?)question, (Guid?)null), (WhatsAppAssistantSpreadsheetPolicy.ContinuedQuestion(spreadsheet, question),
            WhatsAppAssistantSpreadsheetPolicy.ContinuedQuestion(context, question)));
    }

    // Review of task 29b: a form chosen from the list that fits no row, or a continuation whose interpretation ends without a proposal, leaves the
    // spreadsheet as it was. The inbox answers what it kept, and the list is asked again: the question that answered the spreadsheet before does
    // not count, only the answers of its own continuations.
    [Fact]
    public async Task A_chosen_form_that_fits_no_row_or_a_continuation_without_a_proposal_asks_the_list_again()
    {
        var (policy, rows, reader) = Spreadsheet();
        var context = Continued();
        var reference = Continuation(context);
        rows.Reply = new(StructuredDocumentReplyKind.Unknown) { DocumentId = Guid.NewGuid(), Forms = [Collections, Expenses], WasAlreadyRegistered = true };
        reader.AttachmentAnswers.Add((Sheet, null));

        var unfitting = await policy.RegisterAsync(reference, Source(), Operation(reference.RequestId, proposal: true), context, Ct);
        var unproposed = await policy.RegisterAsync(reference, Source(), Operation(reference.RequestId, proposal: false), context, Ct);

        Assert.Equal(((Guid?)Collections.DefinitionId, 1), (Assert.Single(rows.Recognitions).FocusDefinitionId, rows.Registrations.Count));
        Assert.All([unfitting, unproposed], question => Assert.Equal((WhatsAppAssistantDocumentPolicy.Text("SpreadsheetUnknown", "es"), 3),
            (question.Value!.Body, question.Value.List!.Count)));
    }

    // Review of task 29b: the inbox recognized the rows in an attempt whose answer did not commit and answers what it kept. Its notice goes while no
    // continuation of the question answered the spreadsheet (the question did), and once one did, a retry says nothing again.
    [Fact]
    public async Task A_retry_of_the_continuation_answers_the_rows_the_inbox_kept_once()
    {
        var (policy, rows, reader) = Spreadsheet();
        var context = Continued();
        var reference = Continuation(context);
        rows.Reply = Rows(Load(2, 1), Load(3, 2)) with { WasAlreadyRegistered = true, ReplyExpiresAtUtc = Day.AddMinutes(-1) };
        reader.AttachmentAnswers.Add((Sheet, null));

        var notice = await policy.RegisterAsync(reference, Source(), Operation(reference.RequestId, proposal: true), context, Ct);
        reader.AttachmentAnswers.Add((Sheet, Question));
        var again = await policy.RegisterAsync(reference, Source(), Operation(reference.RequestId, proposal: true), context, Ct);

        Assert.StartsWith("Recibí una planilla con 2 filas de «Cobranzas».", notice.Value!.Body, StringComparison.Ordinal);
        Assert.Empty(notice.Value.Loads!);
        Assert.Equal((true, (WhatsAppAssistantTerminalResponse?)null), (again.IsSuccess, again.Value));
        Assert.Equal(2, rows.Recognitions.Count);
    }

    // AB-352: next to a «No responder» or a greeting the proposal is not the first one the operation keeps, and the tap still finds it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_form_chosen_from_the_list_continues_with_the_proposal_of_the_question(bool second)
    {
        var engine = new WhatsAppAssistantSuggestionFixture.Operations(new FakeUnitOfWork());
        var (policy, rows, reader) = Spreadsheet(operations: engine);
        var context = Continued();
        var reference = Reference(context) with { AttachmentMessageId = Sheet };
        var completed = Operation(reference.RequestId, proposal: true);
        var proposal = completed.Proposal!;
        var other = proposal with { Id = Guid.NewGuid(), Capability = new("whatsapp.reply", 2), Role = AssistantCapabilityRole.None,
            Payload = new WhatsAppAssistantReplyPayload("noReply", "fallback", null, null, "Saludo", null, null, null, null) };
        engine.Outcome = second ? completed with { Proposal = other, Proposals = [other, proposal] } : completed;
        reader.Source = Source();
        rows.Reply = new(StructuredDocumentReplyKind.Unknown) { DocumentId = Guid.NewGuid(), Forms = [Collections, Expenses] };

        var choice = await policy.ChooseAsync(reference, proposal.Id, Collections.DefinitionId, context, Ct);

        Assert.Equal(((WhatsAppAssistantTerminalResponse?)null, (Guid?)Collections.DefinitionId, true, true), (choice!.Reply, choice.FocusDefinitionId, choice.Applies, choice.Spreadsheet));
    }

    // RC2-B: the inbox is asked for as many loads as «Formularios por planilla» of the saved agent says, and 3 until it is saved.
    [Theory]
    [InlineData(null, 3)]
    [InlineData(1, 1)]
    [InlineData(10, 10)]
    public async Task The_inbox_is_asked_for_the_loads_of_the_agent(int? saved, int asked)
    {
        var agents = new FakeWhatsAppAssistantAgentReader();
        if (saved is { } loads)
            agents.Agent = new(1, "es", new("Asistente", "", "", "", "", new(null, null)), [], WhatsAppAssistantAgentLimits.DefaultLimits with { MaxSpreadsheetLoads = loads });
        var (policy, rows, reader) = Spreadsheet(agents);
        var context = Continued();
        var reference = Continuation(context);
        rows.Reply = new(StructuredDocumentReplyKind.Unknown) { DocumentId = Guid.NewGuid(), Forms = [Collections, Expenses] };
        reader.AttachmentAnswers.Add((Sheet, null));

        await policy.RegisterAsync(reference, Source(), Operation(reference.RequestId, proposal: false), context, Ct);

        Assert.Equal(asked, Assert.Single(rows.Registrations).MaximumLoads);
    }

    private static readonly Guid Sheet = Guid.NewGuid();
    private static readonly Guid Question = Guid.NewGuid();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (WhatsAppAssistantSpreadsheetPolicy Policy, RowsChannel Rows, FakeWhatsAppAssistantReader Reader) Spreadsheet(
        FakeWhatsAppAssistantAgentReader? agents = null, IAssistantOperations? operations = null)
    {
        var rows = new RowsChannel();
        var reader = new FakeWhatsAppAssistantReader();
        return (new(rows, new UnavailableStructuredDocumentChannel(), null!, new StubWhatsAppFlowEnvironment(), operations!, reader, new FakeTimeProvider(Day),
            agents ?? new FakeWhatsAppAssistantAgentReader()), rows, reader);
    }

    // The continuation of the «No lo reconoce» question with «Cobranzas» chosen from its list.
    private static AssistantChannelContext Continued() => new WhatsAppAssistantContextFixture().Capabilities.Focused(new AssistantChannelContext("whatsapp-assistant", Guid.NewGuid(),
        Guid.NewGuid(), "es", "UTC", new([], []), [new("forms.assistant-candidates", 1), new("whatsapp.no-reply", 1)], [new("assistant_proposal", 1)]),
        Collections.DefinitionId, spreadsheet: true);

    private static WhatsAppAssistantReferenceRow Continuation(AssistantChannelContext context) =>
        Reference(context) with { AttachmentMessageId = Sheet, PreviousRequestId = Question };

    private static WhatsAppAssistantSourceRow Source() => new(Guid.NewGuid(), Guid.NewGuid(), "", Day, Day.AddDays(30))
    {
        Spreadsheet = new(Sheet, $"whatsapp/documents/{Sheet:N}.csv", "cobranzas.csv", 27, new string('b', 64), Day.AddDays(30), JsonSerializer.Serialize(
            new StructuredSpreadsheet("cobranzas.csv", StructuredSpreadsheetKind.Csv, "text/csv", 27, new string('b', 64), "Hoja1", 3, 3, []) { DataRowCount = 2 },
            JsonSerializerOptions.Web)),
    };

    private static AssistantOperationResponse Operation(Guid requestId, bool proposal) => new(requestId, "completed",
        proposal ? new(Guid.NewGuid(), Guid.NewGuid(), new("forms.documents.propose-rows", 1), new RowsPayload(),
            AssistantCapabilityRole.SpreadsheetRows) : null,
        proposal ? new("qualified-model", 3, "qualified-instructions", 7, Day, "whatsapp-assistant") : null, null);

    private sealed record RowsPayload : AssistantCapabilityPayload;

    // The inbox's rows port: what it answers and the requests it got, to register or to recognize.
    private sealed class RowsChannel : IStructuredDocumentRowsChannel
    {
        public StructuredDocumentRowsRegistration Reply { get; set; } = new(StructuredDocumentReplyKind.Unavailable);
        public List<StructuredDocumentRowsRegistrationRequest> Registrations { get; } = [];
        public List<StructuredDocumentRowsRegistrationRequest> Recognitions { get; } = [];

        public Task<StructuredDocumentRowsRegistration> RegisterRowsAsync(StructuredDocumentRowsRegistrationRequest request, CancellationToken cancellationToken)
        {
            Registrations.Add(request);
            return Task.FromResult(Reply);
        }

        public Task<StructuredDocumentRowsRegistration> RecognizeRowsAsync(StructuredDocumentRowsRegistrationRequest request, CancellationToken cancellationToken)
        {
            Recognitions.Add(request);
            return Task.FromResult(Reply);
        }
    }

    private static StructuredDocumentRowsRegistration Rows(params StructuredDocumentRowRegistration[] rows) => new(StructuredDocumentReplyKind.Sure) { Rows = rows };

    private static StructuredDocumentRowRegistration Load(int number, int position) =>
        new(Guid.NewGuid(), null, number, StructuredDocumentRowKind.Load) { Form = Collections, Position = position, Summary = ["$ 95.000"] };

    private static StructuredDocumentRowRegistration Row(int number, StructuredDocumentRowKind kind, StructuredDocumentFormChoice? form = null) =>
        new(Guid.NewGuid(), null, number, kind) { Form = form };
}
