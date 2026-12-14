using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Channels;

/// <summary>
/// AB-338, E4 (rule 7): the load's read and proposal. The read is the reading of E3 for the person's own load; the proposal names only
/// questions of the reading of the same turn, carries the load and revision the server read, and never saves nor confirms.
/// </summary>
public sealed class WhatsAppConversationalLoadCapabilitySourceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime Now = new(2026, 12, 14, 15, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Person = Guid.Parse("0193b100-0000-7000-8000-000000000001");
    private static readonly Guid Contact = Guid.Parse("0193b100-0000-7000-8000-000000000002");
    private static readonly Guid Reason = Guid.Parse("0193b100-0000-7000-8000-000000000003");

    [Fact]
    public async Task The_read_is_the_reading_of_the_persons_own_load_as_formularios_builds_it()
    {
        var (source, proposals, load) = Build();

        var read = await source.ExecuteAsync(Request(WhatsAppConversationalLoadCapabilitySource.ReadId, "{}"), Ct);

        Assert.Equal("read", read.Value.State);
        var payload = Assert.IsType<WhatsAppConversationalLoadReadingPayload>(read.Value.Payload);
        Assert.Equal(("Reporte de incidencia", Reason), (payload.Form, Assert.Single(payload.Questions).FieldId));
        var asked = Assert.Single(proposals.Requests);
        Assert.Equal((load.DefinitionId, load.VersionId, Person, "es"), (asked.DefinitionId, asked.VersionId, asked.ActorUserId, asked.Culture));
        Assert.Empty(asked.Changes);
    }

    [Fact]
    public async Task Without_a_load_in_course_of_the_person_nothing_is_read()
    {
        var (source, _, load) = Build();
        Assert.True(load.Cancel(null, Now).IsSuccess);

        var read = await source.ExecuteAsync(Request(WhatsAppConversationalLoadCapabilitySource.ReadId, "{}"), Ct);

        Assert.Equal(WhatsAppAssistantErrors.Unavailable, read.Error);
    }

    [Fact]
    public async Task A_proposal_carries_the_load_and_revision_read_and_only_a_change_carries_values()
    {
        var (source, _, load) = Build();
        var reading = Reading();

        var change = await source.ExecuteAsync(Request(WhatsAppConversationalLoadCapabilitySource.ProposeId,
            $$"""{"intent":"change","changes":[{"fieldId":"{{Reason}}","value":"Se rompió la persiana","heard":"se rompió"}]}""", reading), Ct);
        var confirm = await source.ExecuteAsync(Request(WhatsAppConversationalLoadCapabilitySource.ProposeId,
            $$"""{"intent":"confirm","changes":[{"fieldId":"{{Reason}}","value":"Otra","heard":null}]}""", reading), Ct);

        var proposed = Assert.IsType<WhatsAppConversationalLoadProposalPayload>(change.Value.Payload);
        Assert.Equal((load.Id, load.Revision, "change"), (proposed.LoadId, proposed.Revision, proposed.Intent));
        Assert.Equal(new WhatsAppConversationalLoadProposedChange(Reason, "Se rompió la persiana", "se rompió"), Assert.Single(proposed.Changes));
        Assert.Empty(Assert.IsType<WhatsAppConversationalLoadProposalPayload>(confirm.Value.Payload).Changes);
        Assert.Equal("complete", change.Value.State);
    }

    [Theory]
    [InlineData("""{"intent":"save","changes":[]}""")]
    [InlineData("""{"intent":"change","changes":[{"fieldId":"0193b100-0000-7000-8000-000000000099","value":"x","heard":null}]}""")]
    [InlineData("""{"intent":"change","changes":[],"loadId":"0193b100-0000-7000-8000-000000000002"}""")]
    public async Task A_proposal_outside_its_contract_is_refused(string arguments)
    {
        var (source, _, _) = Build();

        var proposed = await source.ExecuteAsync(Request(WhatsAppConversationalLoadCapabilitySource.ProposeId, arguments, Reading()), Ct);

        Assert.Equal(WhatsAppAssistantErrors.InvalidProposal, proposed.Error);
    }

    [Fact]
    public async Task Without_the_read_of_the_load_in_the_turn_nothing_is_proposed()
    {
        var (source, _, _) = Build();

        var proposed = await source.ExecuteAsync(Request(WhatsAppConversationalLoadCapabilitySource.ProposeId, """{"intent":"cancel","changes":[]}"""), Ct);

        Assert.Equal(WhatsAppAssistantErrors.Unavailable, proposed.Error);
    }

    [Fact]
    public void What_the_engine_keeps_reads_back_with_the_same_contract()
    {
        var (source, _, _) = Build();
        var payload = new WhatsAppConversationalLoadProposalPayload(Guid.NewGuid(), 2, "cancelAndAsk", []);

        var parsed = source.ParseOutput(WhatsAppAssistantAccessPolicy.LoadProposal, JsonSerializer.Serialize(payload, JsonSerializerOptions.Web));
        var reading = source.ParseOutput(WhatsAppAssistantAccessPolicy.LoadReading,
            JsonSerializer.Serialize(Reading().Payload as WhatsAppConversationalLoadReadingPayload, JsonSerializerOptions.Web));

        var back = Assert.IsType<WhatsAppConversationalLoadProposalPayload>(parsed.Value);
        Assert.Equal((payload.LoadId, payload.Revision, payload.Intent), (back.LoadId, back.Revision, back.Intent));
        Assert.True(reading.IsSuccess);
        Assert.True(source.ParseOutput(WhatsAppAssistantAccessPolicy.LoadProposal, """{"loadId":"0193b100-0000-7000-8000-000000000002","revision":1,"intent":"save","changes":[]}""").IsFailure);
    }

    private static (WhatsAppConversationalLoadCapabilitySource Source, Proposals Proposals, WhatsAppConversationalLoad Load) Build()
    {
        var load = WhatsAppConversationalLoad.Start(Contact, Guid.NewGuid(), Guid.NewGuid(), Person, 1, "es", Now, 24);
        var proposals = new Proposals();
        // Without files the documents' reader is never asked.
        var readings = new WhatsAppConversationalLoadReadingPolicy(proposals, null!);
        return (new(new FakeWhatsAppAssistantHistoryReader { Contact = Contact }, new Loads(load), readings), proposals, load);
    }

    private static AssistantCapabilityRequest Request(string capability, string arguments, params AssistantObservedRead[] reads) =>
        new(Guid.NewGuid(), new("whatsapp-assistant", Person, Person, "es", "America/Argentina/Buenos_Aires", new([], []), [], []),
            new(capability, 1), arguments, reads);

    private static AssistantObservedRead Reading() => new(Guid.NewGuid(), 1, WhatsAppAssistantAccessPolicy.LoadReading,
        new WhatsAppConversationalLoadReadingPayload("Reporte de incidencia", [Question()]));

    private static StructuredConversationQuestion Question() => new(Reason, "shortText", "Qué pasó", null, true, 200, null, null, null);

    private sealed class Proposals : IStructuredConversationProposalSource
    {
        public List<StructuredConversationProposalRequest> Requests { get; } = [];

        public Task<StructuredConversationProposal?> ProposeAsync(StructuredConversationProposalRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult<StructuredConversationProposal?>(new(new("Reporte de incidencia", [Question()]),
                new Dictionary<string, string>(), [], []));
        }
    }

    private sealed class Loads(WhatsAppConversationalLoad load) : IWhatsAppConversationalLoadReader
    {
        public Task<WhatsAppConversationalLoadRow?> FindActiveAsync(Guid contactId, CancellationToken cancellationToken) =>
            Task.FromResult(contactId == load.ContactId && load.IsActive ? WhatsAppConversationalLoadRow.From(load) : null);

        public Task<WhatsAppConversationalLoadCaptureRow?> FindConfirmingAsync(Guid contactId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> ListConfirmingContactsAsync(IReadOnlyCollection<Guid> excluded, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> ListExpiredContactsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
