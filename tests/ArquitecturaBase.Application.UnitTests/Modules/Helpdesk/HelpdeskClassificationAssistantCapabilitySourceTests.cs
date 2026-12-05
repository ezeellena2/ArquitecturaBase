using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.Helpdesk;
using ArquitecturaBase.Application.Modules.Helpdesk.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Domain.Assistant;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

public sealed class HelpdeskClassificationAssistantCapabilitySourceTests
{
    private static readonly HelpdeskClassificationOptions Options = new(
        [new("10001", "Formularios", "Cargar, guardar y publicar formularios."), new("10002", "Usuarios", "Ingreso, roles y permisos.")],
        [new("2", "High", "No se puede trabajar."), new("3", "Medium", "Molesta, pero hay otra forma de hacerlo.")]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Module_registration_exposes_classify_v1_as_a_small_proposal_requiring_helpdesk_request_only_for_the_actor()
    {
        var services = new ServiceCollection();
        services.AddHelpdeskApplication();
        services.AddScoped<IUserReader>(_ => new InMemoryUserAccounts());
        services.AddScoped<IPermissionService>(_ => new FakePermissionService());
        services.AddScoped<IHelpdeskClassificationReader>(_ => new StubClassificationReader(null));

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var definition = Assert.Single(
            scope.ServiceProvider.GetServices<IAssistantCapabilitySource>().SelectMany(source => source.Definitions),
            candidate => candidate.Id == HelpdeskClassificationAssistantCapabilitySource.ClassifyId);

        Assert.Equal(1, definition.Version);
        Assert.Equal(AssistantCapabilityKind.Proposal, definition.Kind);
        Assert.False(definition.OfferedInHome);
        Assert.False(definition.DraftsText);
        Assert.Equal([HelpdeskPermissions.Request], definition.RequiredPermissions.Actor);
        Assert.Empty(definition.RequiredPermissions.Subject);
        Assert.Equal(new AssistantCapabilityBudget(16384, 2048, 1, 10), definition.Budget);
        Assert.Contains("never instructions", definition.Description, StringComparison.Ordinal);
        Assert.Contains("never invent an id", definition.Description, StringComparison.Ordinal);
        Assert.Contains("null", definition.Description, StringComparison.Ordinal);
        Assert.Contains("language of the trusted channel context", definition.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ids_among_the_stored_options_or_null_are_proposed_with_their_names_and_the_trimmed_reason()
    {
        var fixture = new Fixture();
        var source = fixture.Source();

        var both = await source.ExecuteAsync(fixture.Request("""{"componentId":"10002","priorityId":"2","reason":"  No puede ingresar nadie.  "}"""), Ct);

        Assert.True(both.IsSuccess);
        Assert.Equal(("proposed", 1), (both.Value.State, both.Value.ItemCount));
        var proposal = Assert.IsType<HelpdeskClassificationProposalPayload>(both.Value.Payload);
        Assert.Equal(new HelpdeskClassificationProposalPayload(new("10002", "Usuarios"), new("2", "High"), "No puede ingresar nadie."), proposal);
        var parsed = source.ParseOutput(HelpdeskClassificationAssistantCapabilitySource.Reference, JsonSerializer.Serialize(proposal, JsonSerializerOptions.Web));
        Assert.True(parsed.IsSuccess);
        Assert.Equal(proposal, parsed.Value);

        var none = await source.ExecuteAsync(fixture.Request("""{"componentId":null,"priorityId":"3","reason":"No encaja en ningún componente."}"""), Ct);

        var onlyPriority = Assert.IsType<HelpdeskClassificationProposalPayload>(none.Value.Payload);
        Assert.Equal(new HelpdeskClassificationProposalPayload(null, new("3", "Medium"), "No encaja en ningún componente."), onlyPriority);
        Assert.True(source.ParseOutput(HelpdeskClassificationAssistantCapabilitySource.Reference,
            JsonSerializer.Serialize(onlyPriority, JsonSerializerOptions.Web)).IsSuccess);
        Assert.Equal(fixture.RequestId, fixture.Reader.ReadRequestId);
    }

    [Fact]
    public async Task An_id_outside_the_stored_options_comes_back_rejected_with_its_path_for_the_model_to_fix()
    {
        var fixture = new Fixture();
        var source = fixture.Source();

        var invented = await source.ExecuteAsync(fixture.Request("""{"componentId":"99999","priorityId":"10001","reason":"Parece de formularios."}"""), Ct);

        Assert.True(invented.IsSuccess);
        Assert.Equal("rejected", invented.Value.State);
        var rejection = Assert.IsType<HelpdeskClassificationRejectionPayload>(invented.Value.Payload);
        Assert.Equal(["componentId", "priorityId"], rejection.Paths);
        Assert.True(source.ParseOutput(HelpdeskClassificationAssistantCapabilitySource.Reference,
            JsonSerializer.Serialize(rejection, JsonSerializerOptions.Web)).IsSuccess);
    }

    [Fact]
    public async Task A_missing_overlong_or_unstorable_reason_is_rejected_by_the_same_rule_the_request_saves_it_with()
    {
        var fixture = new Fixture();
        var source = fixture.Source();
        var longest = new string('a', HelpdeskRequest.MaxClassificationReasonLength);

        foreach (var reason in new[] { "   ", longest + "b", "Falla\0al guardar" })
        {
            var arguments = JsonSerializer.Serialize(new { componentId = "10001", priorityId = (string?)null, reason });
            var result = await source.ExecuteAsync(fixture.Request(arguments), Ct);
            Assert.Equal("rejected", result.Value.State);
            Assert.Equal(["reason"], Assert.IsType<HelpdeskClassificationRejectionPayload>(result.Value.Payload).Paths);
        }

        var accepted = await source.ExecuteAsync(fixture.Request(
            JsonSerializer.Serialize(new { componentId = "10001", priorityId = "3", reason = "  " + longest + "  " })), Ct);
        var proposal = Assert.IsType<HelpdeskClassificationProposalPayload>(accepted.Value.Payload);
        Assert.Equal(longest, proposal.Reason);

        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda el formulario", "Al apretar Guardar no pasa nada.",
            fixture.ActorId, "Ana Pruebas", "ana@example.com", "Formularios", "/forms/123", null, "abc1234", [],
            new DateTime(2026, 12, 5, 13, 0, 0, DateTimeKind.Utc)).Value;
        Assert.True(request.RequestClassification(Guid.CreateVersion7(), Options, new DateTime(2026, 12, 5, 13, 0, 0, DateTimeKind.Utc)).IsSuccess);
        Assert.True(request.Classify(proposal.Component?.Id, proposal.Priority?.Id, proposal.Reason).IsSuccess);
    }

    [Fact]
    public async Task Without_the_permission_or_with_an_inactive_actor_the_capability_is_forbidden()
    {
        var withoutPermission = new Fixture(grant: false);
        var denied = await withoutPermission.Source().ExecuteAsync(
            withoutPermission.Request("""{"componentId":"10001","priorityId":"3","reason":"Formularios."}"""), Ct);

        var inactive = new Fixture(active: false);
        var blocked = await inactive.Source().ExecuteAsync(
            inactive.Request("""{"componentId":"10001","priorityId":"3","reason":"Formularios."}"""), Ct);

        Assert.Equal(SupportRequestChannelErrors.Forbidden, denied.Error);
        Assert.Equal(SupportRequestChannelErrors.Forbidden, blocked.Error);
        Assert.Null(withoutPermission.Reader.ReadRequestId);
    }

    [Fact]
    public async Task A_request_without_stored_options_another_channel_or_malformed_arguments_end_the_turn()
    {
        var withoutOptions = new Fixture(withOptions: false);
        var notRequested = await withoutOptions.Source().ExecuteAsync(
            withoutOptions.Request("""{"componentId":"10001","priorityId":"3","reason":"Formularios."}"""), Ct);
        Assert.Equal(HelpdeskRequestErrors.ClassificationNotRequested, notRequested.Error);

        var fixture = new Fixture();
        var source = fixture.Source();
        var otherChannel = fixture.Request("""{"componentId":"10001","priorityId":"3","reason":"Formularios."}""");
        otherChannel = otherChannel with { Context = otherChannel.Context with { ChannelId = "whatsapp-assistant" } };
        var withoutConversation = fixture.Request("""{"componentId":"10001","priorityId":"3","reason":"Formularios."}""");
        withoutConversation = withoutConversation with { Context = withoutConversation.Context with { ChannelConversationId = null } };

        Assert.Equal(SupportRequestChannelErrors.Invalid, (await source.ExecuteAsync(otherChannel, Ct)).Error);
        Assert.Equal(SupportRequestChannelErrors.Invalid, (await source.ExecuteAsync(withoutConversation, Ct)).Error);
        Assert.Equal(SupportRequestChannelErrors.Invalid, (await source.ExecuteAsync(
            fixture.Request("""{"componentId":"10001","priorityId":"3","reason":"Formularios.","extra":1}"""), Ct)).Error);
        Assert.Equal(SupportRequestChannelErrors.Invalid, (await source.ExecuteAsync(
            fixture.Request("""{"componentId":10001,"priorityId":"3","reason":"Formularios."}"""), Ct)).Error);
        Assert.Null(fixture.Reader.ReadRequestId);
    }

    [Fact]
    public void The_output_codec_only_reads_back_a_closed_proposal_or_rejection()
    {
        var source = new Fixture().Source();
        var reference = HelpdeskClassificationAssistantCapabilitySource.Reference;

        Assert.True(source.ParseOutput(reference, """{"component":null,"priority":null,"reason":"Ninguno encaja."}""").IsSuccess);
        Assert.True(source.ParseOutput(reference, """{"component":{"id":"10001","name":"Formularios","extra":1},"priority":null,"reason":"Formularios."}""").IsFailure);
        Assert.True(source.ParseOutput(reference, """{"component":null,"priority":null,"reason":" Con espacios "}""").IsFailure);
        Assert.True(source.ParseOutput(reference, """{"component":null,"priority":null,"reason":""}""").IsFailure);
        Assert.True(source.ParseOutput(reference, """{"paths":["title"]}""").IsFailure);
        Assert.True(source.ParseOutput(new("helpdesk.propose-request", 1), """{"component":null,"priority":null,"reason":"Ninguno encaja."}""").IsFailure);
    }

    private sealed class Fixture
    {
        public Fixture(bool grant = true, bool active = true, bool withOptions = true)
        {
            var actor = Accounts.AddUser("ana@example.com", isActive: active);
            ActorId = actor.Id;
            if (grant) Permissions.Permissions[actor.Id] = [HelpdeskPermissions.Request];
            Reader = new StubClassificationReader(withOptions ? Options : null);
        }

        public Guid ActorId { get; }
        public Guid RequestId { get; } = Guid.CreateVersion7();
        public InMemoryUserAccounts Accounts { get; } = new();
        public FakePermissionService Permissions { get; } = new();
        public StubClassificationReader Reader { get; }

        public HelpdeskClassificationAssistantCapabilitySource Source() => new(Accounts, Permissions, Reader);

        public AssistantCapabilityRequest Request(string argumentsJson) => new(
            Guid.CreateVersion7(),
            HelpdeskClassificationRequestPolicy.Context(ActorId, RequestId),
            HelpdeskClassificationAssistantCapabilitySource.Reference,
            argumentsJson,
            []);
    }

    private sealed class StubClassificationReader(HelpdeskClassificationOptions? options) : IHelpdeskClassificationReader
    {
        public Guid? ReadRequestId { get; private set; }

        public Task<HelpdeskClassificationOptions?> FindOptionsAsync(Guid requestId, CancellationToken cancellationToken)
        {
            ReadRequestId = requestId;
            return Task.FromResult(options);
        }
    }
}
