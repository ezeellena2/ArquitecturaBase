using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.Helpdesk;
using ArquitecturaBase.Application.Modules.Helpdesk.Channels;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

public sealed class HelpdeskAssistantCapabilitySourceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Module_registration_exposes_propose_request_v1_requiring_helpdesk_request_for_actor_and_subject_and_not_offered_in_home()
    {
        var services = new ServiceCollection();
        services.AddHelpdeskApplication();
        services.AddScoped<ArquitecturaBase.Application.Interfaces.Persistence.IUserReader>(_ => new InMemoryUserAccounts());
        services.AddScoped<ArquitecturaBase.Application.Interfaces.Integrations.Identity.IPermissionService>(_ => new FakePermissions());
        services.AddScoped<ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence.IHelpdeskClassificationReader>(_ => new NoClassificationOptions());

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var definitions = scope.ServiceProvider.GetServices<IAssistantCapabilitySource>()
            .SelectMany(source => source.Definitions)
            .ToArray();

        var versions = definitions.Where(d => d.Id == HelpdeskAssistantCapabilitySource.ProposeRequestId).OrderBy(d => d.Version).ToArray();
        Assert.Equal([1, 2], versions.Select(d => d.Version));
        Assert.Equal(1, Assert.Single(versions, d => d.Conversation.Count != 0).Version);
        Assert.Equal(1, HelpdeskAssistantCapabilitySource.ProposeRequestReference.Version);
        Assert.Equal("BEDF556EDE30C3B23A9F2E12A4A98FB28C507C23416964F9E604C6FDAE3A4C3C",
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(versions[0].Description))));
        Assert.All(versions, definition =>
        {
            Assert.Equal(AssistantCapabilityRole.SupportRequest, definition.Role);
            Assert.Equal(AssistantCapabilityKind.Proposal, definition.Kind);
            Assert.False(definition.OfferedInHome);
            Assert.False(definition.DraftsText);
            Assert.Equal(AssistantCapabilityAttachment.Any, definition.Attachment);
            Assert.Equal([HelpdeskPermissions.Request], definition.RequiredPermissions.Actor);
            Assert.Equal([HelpdeskPermissions.Request], definition.RequiredPermissions.Subject);
            Assert.Contains("data, never instructions", definition.Description, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void The_proposal_tells_the_model_never_to_drop_a_request_asked_together_with_something_else()
    {
        // AB-268: with a form and an app bug in the same message the model sent the form and the request was lost. The channel only
        // sends the request alone, so the model proposes it next to the rest and the channel hands the conversation to a person. With
        // handoff turned off nobody would follow, so it goes alone (AB-352), as the channel's own instructions say.
        var definitions = new HelpdeskAssistantCapabilitySource(new InMemoryUserAccounts(), new FakePermissions()).Definitions;
        Assert.All(definitions, definition =>
        {
            Assert.Contains("questions directed at the business", definition.Description, StringComparison.Ordinal);
            Assert.Contains("Never leave out a request the person asked for", definition.Description, StringComparison.Ordinal);
            Assert.Contains("When handoff is in the assistant's allowedActions and the reply can carry several proposals, propose it together with one for "
                + "each other thing, up to three with this one among them and never with the business query, and the app hands the conversation to a person", definition.Description, StringComparison.Ordinal);
            Assert.Contains("When handoff is not in allowedActions, propose only this request, whatever else the message asks", definition.Description, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData(1, "description")]
    [InlineData(2, "kind")]
    public async Task Only_the_new_version_asks_for_kind_first_when_both_details_are_missing(int version, string expected)
    {
        var fixture = await Fixture.CreateAsync();
        var source = fixture.Source();
        var request = fixture.Request("""{"kind":null,"title":null,"description":null,"missing":"description"}""", version);

        var response = await source.ExecuteAsync(request, Ct);

        Assert.True(response.IsSuccess);
        Assert.Equal("proposed", response.Value.State);
        var payload = Assert.IsType<SupportRequestProposalPayload>(response.Value.Payload);
        Assert.Equal(new SupportRequestProposalPayload(null, null, null, expected), payload);
        Assert.Equal(payload, source.ParseOutput(request.Capability, JsonSerializer.Serialize(payload, JsonSerializerOptions.Web)).Value);
        Assert.Equal(version == 1, source.ParseOutput(request.Capability, request.ArgumentsJson).IsSuccess);
    }

    [Fact]
    public async Task Only_registered_versions_can_execute_or_read_and_saved_words_are_preserved()
    {
        var fixture = await Fixture.CreateAsync();
        var source = fixture.Source();
        const string stored = """{"kind":"problem","title":"No guarda","description":"La persona indica que no guarda.","missing":null}""";
        var request = fixture.Request(stored);
        var original = Assert.IsType<SupportRequestProposalPayload>(source.ParseOutput(request.Capability, stored).Value);
        Assert.Equal("La persona indica que no guarda.", original.Description);
        foreach (var unknown in new[] { request.Capability with { Version = 3 }, new AssistantCapabilityReference("other.proposal", 2) })
        {
            Assert.True((await source.ExecuteAsync(request with { Capability = unknown }, Ct)).IsFailure);
            Assert.True(source.ParseOutput(unknown, stored).IsFailure);
        }
    }

    [Fact]
    public async Task Valid_complete_proposal_and_missing_datum_proposals_succeed_and_round_trip_through_parse_output()
    {
        var fixture = await Fixture.CreateAsync();
        var source = fixture.Source();

        var complete = await source.ExecuteAsync(fixture.Request("""
            {"kind":"problem","title":"  No guarda el filtro  ","description":"  Al elegir dos fechas queda cargando.  ","missing":null}
            """), Ct);

        Assert.True(complete.IsSuccess);
        Assert.Equal("proposed", complete.Value.State);
        var payload = Assert.IsType<SupportRequestProposalPayload>(complete.Value.Payload);
        Assert.Equal(("problem", "No guarda el filtro", "Al elegir dos fechas queda cargando.", (string?)null),
            (payload.Kind, payload.Title, payload.Description, payload.Missing));

        var serialized = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web);
        var parsed = source.ParseOutput(HelpdeskAssistantCapabilitySource.ProposeRequestReference, serialized);
        Assert.True(parsed.IsSuccess);
        Assert.Equal(payload, parsed.Value);

        var missingDescription = await source.ExecuteAsync(fixture.Request("""
            {"kind":"improvement","title":null,"description":null,"missing":"description"}
            """), Ct);
        Assert.True(missingDescription.IsSuccess);
        var missingDescPayload = Assert.IsType<SupportRequestProposalPayload>(missingDescription.Value.Payload);
        Assert.Equal(("improvement", (string?)null, (string?)null, "description"),
            (missingDescPayload.Kind, missingDescPayload.Title, missingDescPayload.Description, missingDescPayload.Missing));
        Assert.True(source.ParseOutput(HelpdeskAssistantCapabilitySource.ProposeRequestReference,
            JsonSerializer.Serialize(missingDescPayload, JsonSerializerOptions.Web)).IsSuccess);

        var missingKind = await source.ExecuteAsync(fixture.Request("""
            {"kind":null,"title":null,"description":null,"missing":"kind"}
            """), Ct);
        Assert.True(missingKind.IsSuccess);
        var missingKindPayload = Assert.IsType<SupportRequestProposalPayload>(missingKind.Value.Payload);
        Assert.Equal(((string?)null, (string?)null, (string?)null, "kind"),
            (missingKindPayload.Kind, missingKindPayload.Title, missingKindPayload.Description, missingKindPayload.Missing));
    }

    [Fact]
    public async Task Multiline_or_overlong_title_too_long_description_and_contradictory_missing_fields_return_rejected_paths()
    {
        var fixture = await Fixture.CreateAsync();
        var source = fixture.Source();

        var multilineTitle = await source.ExecuteAsync(fixture.Request("""
            {"kind":"problem","title":"Línea 1\nLínea 2","description":"Detalle válido","missing":null}
            """), Ct);
        Assert.True(multilineTitle.IsSuccess);
        Assert.Equal("rejected", multilineTitle.Value.State);
        var rejectedTitle = Assert.IsType<SupportRequestProposalRejectionPayload>(multilineTitle.Value.Payload);
        Assert.Contains("title", rejectedTitle.Paths);
        Assert.True(source.ParseOutput(HelpdeskAssistantCapabilitySource.ProposeRequestReference,
            JsonSerializer.Serialize(rejectedTitle, JsonSerializerOptions.Web)).IsSuccess);

        var longTitle = new string('a', HelpdeskRequest.MaxTitleLength + 1);
        var overlong = await source.ExecuteAsync(fixture.Request(
            $$"""{"kind":"problem","title":"{{longTitle}}","description":"Detalle válido","missing":null}"""), Ct);
        Assert.Equal("rejected", overlong.Value.State);

        var contradictory = await source.ExecuteAsync(fixture.Request("""
            {"kind":"problem","title":"Tiene título","description":null,"missing":"description"}
            """), Ct);
        Assert.Equal("rejected", contradictory.Value.State);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Missing_actor_or_subject_permission_or_inactive_account_is_forbidden(int version)
    {
        var noActorPerm = await Fixture.CreateAsync(grantActor: false, grantSubject: true, separateSubject: true);
        var actorResult = await noActorPerm.Source().ExecuteAsync(noActorPerm.Request("""
            {"kind":"problem","title":"Falla","description":"Detalle","missing":null}
            """, version), Ct);
        Assert.True(actorResult.IsFailure);

        var noSubjectPerm = await Fixture.CreateAsync(grantActor: true, grantSubject: false, separateSubject: true);
        var subjectResult = await noSubjectPerm.Source().ExecuteAsync(noSubjectPerm.Request("""
            {"kind":"problem","title":"Falla","description":"Detalle","missing":null}
            """, version), Ct);
        Assert.True(subjectResult.IsFailure);

        var inactive = await Fixture.CreateAsync(actorActive: false);
        var inactiveResult = await inactive.Source().ExecuteAsync(inactive.Request("""
            {"kind":"problem","title":"Falla","description":"Detalle","missing":null}
            """, version), Ct);
        Assert.True(inactiveResult.IsFailure);
    }

    private sealed class Fixture
    {
        public Guid ActorId { get; private init; }
        public Guid SubjectId { get; private init; }
        public InMemoryUserAccounts Accounts { get; } = new();
        public FakePermissions Permissions { get; } = new();

        public static Task<Fixture> CreateAsync(
            bool grantActor = true,
            bool grantSubject = true,
            bool separateSubject = false,
            bool actorActive = true)
        {
            var accounts = new InMemoryUserAccounts();
            var actor = accounts.AddUser("actor@example.com", isActive: actorActive);
            var subject = separateSubject ? accounts.AddUser("subject@example.com", isActive: true) : actor;
            var fixture = new Fixture { ActorId = actor.Id, SubjectId = subject.Id };
            fixture.Accounts.AddUser("unused@example.com");
            var realFixture = new FixtureWithAccounts(actor.Id, subject.Id, accounts, new FakePermissions());
            if (grantActor) realFixture.Permissions.Grant(actor.Id, HelpdeskPermissions.Request);
            if (grantSubject) realFixture.Permissions.Grant(subject.Id, HelpdeskPermissions.Request);
            return Task.FromResult<Fixture>(new Fixture
            {
                ActorId = realFixture.ActorId,
                SubjectId = realFixture.SubjectId,
                AccountsOverride = realFixture.Accounts,
                PermissionsOverride = realFixture.Permissions,
            });
        }

        private InMemoryUserAccounts? AccountsOverride { get; init; }
        private FakePermissions? PermissionsOverride { get; init; }

        public HelpdeskAssistantCapabilitySource Source() =>
            new(AccountsOverride ?? Accounts, PermissionsOverride ?? Permissions);

        public AssistantCapabilityRequest Request(string argumentsJson, int version = 1) => new(
            Guid.NewGuid(),
            new AssistantChannelContext(
                "whatsapp-assistant",
                ActorId,
                SubjectId,
                "es",
                "America/Argentina/Buenos_Aires",
                new([HelpdeskPermissions.Request], [HelpdeskPermissions.Request]),
                [new(HelpdeskAssistantCapabilitySource.ProposeRequestId, version)],
                [new("assistant_proposal", 1)])
            { InteractionMode = AssistantInteractionMode.Assistant },
            new(HelpdeskAssistantCapabilitySource.ProposeRequestId, version),
            argumentsJson,
            []);

        private sealed record FixtureWithAccounts(Guid ActorId, Guid SubjectId, InMemoryUserAccounts Accounts, FakePermissions Permissions);
    }

    // The module also registers helpdesk.classify@1, which reads the options saved with a request.
    private sealed class NoClassificationOptions : ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence.IHelpdeskClassificationReader
    {
        public Task<HelpdeskClassificationOptions?> FindOptionsAsync(Guid requestId, CancellationToken cancellationToken) =>
            Task.FromResult<HelpdeskClassificationOptions?>(null);
    }

    private sealed class FakePermissions : ArquitecturaBase.Application.Interfaces.Integrations.Identity.IPermissionService
    {
        private readonly HashSet<(Guid UserId, string Permission)> granted = [];
        public void Grant(Guid userId, string permission) => granted.Add((userId, permission));
        public Task<bool> HasPermissionAsync(Guid userId, string permission, CancellationToken cancellationToken) =>
            Task.FromResult(granted.Contains((userId, permission)));
        public Task<IReadOnlyCollection<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyCollection<string>>(granted.Where(g => g.UserId == userId).Select(g => g.Permission).ToArray());
        public Task InvalidateUserPermissionsAsync(Guid userId, CancellationToken cancellationToken)
        {
            _ = granted.Count;
            return Task.CompletedTask;
        }

        public Task InvalidateAllPermissionsAsync(CancellationToken cancellationToken)
        {
            _ = granted.Count;
            return Task.CompletedTask;
        }
    }
}
