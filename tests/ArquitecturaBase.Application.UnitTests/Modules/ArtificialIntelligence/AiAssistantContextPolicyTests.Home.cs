using ArquitecturaBase.Application.Channels;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Channels.SystemQueries;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Files;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.ArtificialIntelligence;
using System.Text.Json;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

public sealed partial class AiAssistantContextPolicyTests
{
    private static readonly string[] HomeQueryIds = ["users.summary", "roles.list", "roles.permissions", "system.help", "business.information"];

    [Fact]
    public async Task Bootstrap_exposes_only_the_five_Home_queries_even_when_a_foreign_source_is_installed()
    {
        var host = new Host("en");
        var source = new BootstrapCatalogSource([.. HomeQueryIds, "fixture.foreign-proposal"]);
        var catalog = new AiAssistantCapabilityCatalogPolicy([source], host.Permissions);
        var limits = new AiAssistantLimits();
        var guard = new AiAssistantAccessGuard(host.Users, host.Permissions,new AiAssistantTextProfilePolicy([new(AiProvider.OpenAI, "model", limits.ContextBytes, true, true) {Id="home"}], limits, NoConnectionChecks.Instance),
            new FakeCurrentUser { UserId = host.UserId }, catalog, new([], [], new MemoryPrivateFileStore()), FictionalCredentials.Policy);
        var reads = Bootstrap(host, guard, catalog, limits);
        var result = await reads.BootstrapAsync(TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess);
        Assert.Equal(HomeQueryIds.Order(StringComparer.Ordinal), result.Value.Suggestions.Select(item => item.Id).Order(StringComparer.Ordinal));
        Assert.Equal(0, source.Executions);
    }

    [Fact]
    public async Task Bootstrap_still_requires_the_Home_actors_own_permission()
    {
        var host = new Host("es");
        host.Permissions.Permissions[host.UserId] = [];
        var source = new BootstrapCatalogSource(HomeQueryIds);
        var catalog = new AiAssistantCapabilityCatalogPolicy([source], host.Permissions);
        var limits = new AiAssistantLimits();
        var guard = new AiAssistantAccessGuard(host.Users, host.Permissions,new AiAssistantTextProfilePolicy([new(AiProvider.OpenAI, "model", limits.ContextBytes, true, true) {Id="home"}], limits, NoConnectionChecks.Instance),
            new FakeCurrentUser { UserId = host.UserId }, catalog, new([], [], new MemoryPrivateFileStore()), FictionalCredentials.Policy);
        var reads = Bootstrap(host, guard, catalog, limits);
        var result = await reads.BootstrapAsync(TestContext.Current.CancellationToken);
        Assert.Equal(AiAssistantErrors.Forbidden, result.Error);
        Assert.Equal(0, source.Executions);
    }

    [Fact]
    public async Task A_capability_its_owner_offers_in_Home_joins_the_catalog_without_a_core_suggestion()
    {
        var host = new Host("es");
        var source = new BootstrapCatalogSource([.. HomeQueryIds, "fixture.home-offered"], ["fixture.home-offered"]);
        var catalog = new AiAssistantCapabilityCatalogPolicy([source], host.Permissions);
        var limits = new AiAssistantLimits();
        var guard = new AiAssistantAccessGuard(host.Users, host.Permissions,new AiAssistantTextProfilePolicy([new(AiProvider.OpenAI, "model", limits.ContextBytes, true, true) {Id="home"}], limits, NoConnectionChecks.Instance),
            new FakeCurrentUser { UserId = host.UserId }, catalog, new([], [], new MemoryPrivateFileStore()), FictionalCredentials.Policy);
        var reads = Bootstrap(host, guard, catalog, limits);
        var result = await reads.BootstrapAsync(TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess);
        Assert.Equal(HomeQueryIds.Order(StringComparer.Ordinal), result.Value.Suggestions.Select(item => item.Id).Order(StringComparer.Ordinal));
        var context = guard.HomeContext(host.UserId, "es", "UTC");
        Assert.Contains(new AssistantCapabilityReference("fixture.home-offered", 1), context.AllowedCapabilities);
        Assert.Equal([new AssistantTerminalReference("assistant_answer", 2)], context.AllowedTerminals);
    }

    [Theory]
    [InlineData("external", true)]
    [InlineData("ordinary", true)]
    [InlineData("sensitive read", false)]
    [InlineData("inherited private history", false)]
    [InlineData("legacy follow-up", false)]
    public async Task External_tool_offers_respect_the_provenance_of_previous_exchanges(string previous, bool expectedOffer)
    {
        var ct = TestContext.Current.CancellationToken;
        var family = PreparedAssistantCapabilitySource.Definition("external.family") with { ExternalToolFamily = true, OfferedInHome = true };
        var source = new PreparedAssistantCapabilitySource([.. HomeQueryIds.Select(id => PreparedAssistantCapabilitySource.Definition(id)), family]);
        var offer = new AssistantExternalToolOffer(new(family.Id, family.Version), "opaque_123", "Read the public catalog.",
            family.InputSchemaJson, "catalog.read", "owner-only-selection");
        source.ExternalTools = [offer];
        var host = new Host("en", sources: [source]);
        host.Permissions.Permissions[host.UserId] = [ArtificialIntelligencePermissions.AssistantUse, offer.RequiredPermission];
        var connection = await new ConnectionReader().FindAsync(ct);
        var captured = await host.Guard.CaptureHomeProfileAsync(connection, host.UserId, "en", "UTC", AssistantAttachmentKind.None, ct);
        Assert.True(captured.IsSuccess);
        Assert.Contains(offer.RequiredPermission, captured.Value.ChannelContext.RequiredPermissions.Actor);
        Assert.Equal(AiAssistantCapabilityCatalogPolicy.Reserve(offer), Assert.Single(captured.Value.ExternalTools!));
        var current = host.Reader.Row with { ExecutionProfileJson = JsonSerializer.Serialize(captured.Value, AiAssistantResponsePolicy.JsonOptions) };
        host.Reader.Row = current;
        host.Protector.Contents["earlier-question"] = "Earlier question";
        host.Protector.Contents["earlier-answer"] = previous switch
        {
            "legacy follow-up" => """{"kind":"answer","text":"Earlier answer","evidenceIds":[]}""",
            "inherited private history" => """{"kind":"answer","text":"Earlier answer","evidenceIds":[],"inheritedPrivateContext":true}""",
            _ => """{"kind":"answer","text":"Earlier answer","evidenceIds":[],"inheritedPrivateContext":false}"""
        };
        host.Reader.History =
        [
            current,
            current with
            {
                Id = Guid.NewGuid(), Ordinal = 2, State = AiAssistantTurnState.Completed, ProtectedQuestion = "earlier-question",
                ProtectedAnswer = "earlier-answer",
                ToolResults = previous switch
                {
                    "external" => [new(1, family.Id, family.Version, "unread-external")],
                    "sensitive read" => [new(1, "users.summary", 1, "unread-internal")],
                    _ => []
                }
            }
        ];

        var prepared = await host.Policy.PrepareAsync(host.Claim, ct);
        Assert.True(prepared.IsSuccess);
        var request = prepared.Value.ProviderRequest;
        Assert.DoesNotContain(request.Tools, tool => tool.Name == family.Id);
        if (previous == "external") Assert.Single(request.Messages);
        else Assert.Contains(request.Messages, message => message.Text == "Earlier answer");
        if (expectedOffer)
        {
            var external = Assert.Single(request.Tools, tool => tool.Name == offer.Name);
            Assert.True(external.ValidatedByOwner);
            Assert.Equal(offer.Description, external.Description);
            Assert.Equal(offer.InputSchemaJson, external.ParametersJson);
            Assert.Contains("external-untrusted", request.SystemPrompt, StringComparison.Ordinal);
            Assert.DoesNotContain(offer.Selection, JsonSerializer.Serialize(request), StringComparison.Ordinal);
        }
        else Assert.DoesNotContain(request.Tools, tool => tool.Name == offer.Name);
    }

    [Fact]
    public async Task A_past_business_read_sends_only_its_question()
    {
        var host = new Host("es", sources: [new SnapshotPersonalSource()]);
        host.Protector.Contents["query-question"] = "¿Cuánto vendimos ayer?";
        host.Protector.Contents["query-answer"] = """{"kind":"answer","text":"Se vendieron 1.234 unidades","evidenceIds":[]}""";
        var current = host.Reader.Row;
        host.Reader.History = [current, current with { Id = Guid.NewGuid(), Ordinal = 2, State = AiAssistantTurnState.Completed,
            ProtectedQuestion = "query-question", ProtectedAnswer = "query-answer", ToolResults = [new(1, AssistantReadProposal.Reference.Id, 1, "unread-result")] }];

        var result = await host.Policy.PrepareAsync(host.Claim, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(["¿Cuánto vendimos ayer?", "[business_query]", "Current question" + host.HomeTime],
            result.Value.ProviderRequest.Messages.Select(message => message.Text));
    }

    // I20: opening Home asks only how many turns are waiting, which the index by state answers; the measurement of the whole table, which
    // the reader double refuses, stays for the worker.
    [Theory]
    [InlineData(3, "available")]
    [InlineData(4, "capacityLimited")]
    public async Task Bootstrap_counts_only_the_pending_turns_without_measuring_the_table(int pending, string availability)
    {
        var host = new Host("es");
        host.Reader.Pending = pending;
        var source = new BootstrapCatalogSource(HomeQueryIds);
        var catalog = new AiAssistantCapabilityCatalogPolicy([source], host.Permissions);
        var limits = new AiAssistantLimits { PendingCapacity = 4 };
        var guard = new AiAssistantAccessGuard(host.Users, host.Permissions,new AiAssistantTextProfilePolicy([new(AiProvider.OpenAI, "model", limits.ContextBytes, true, true) {Id="home"}], limits, NoConnectionChecks.Instance),
            new FakeCurrentUser { UserId = host.UserId }, catalog, new([], [], new MemoryPrivateFileStore()), FictionalCredentials.Policy);

        var result = await Bootstrap(host, guard, catalog, limits).BootstrapAsync(TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(availability, result.Value.Availability);
    }

    // The bootstrap of the Home actor, without an owner that lets anyone attach: these cases look at the catalog and the microphone.
    private static AiAssistantBootstrapPolicy Bootstrap(Host host, AiAssistantAccessGuard guard, AiAssistantCapabilityCatalogPolicy catalog,
        AiAssistantLimits limits) => new(host.Reader, new ConnectionReader(), host.Permissions, guard, catalog, limits,
            new AiAssistantHomeAttachmentPolicy(new MemoryPrivateFileStore(), new UnavailableStructuredAttachmentReader(), null!, null!));

    private sealed class BootstrapCatalogSource(IReadOnlyList<string> ids, IReadOnlyCollection<string>? offeredInHome = null) : IAssistantCapabilitySource
    {
        public int Executions { get; private set; }
        public IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; } = ids.Select(id => new AssistantCapabilityDefinition(id, 1,
            id == "fixture.foreign-proposal" ? AssistantCapabilityKind.Proposal : AssistantCapabilityKind.Read, "fixture",
            """{"type":"object","properties":{},"required":[],"additionalProperties":false}""",
            SystemQueryCapabilityCodec.OutputSchemaJson, new([], []), new(4096, 16384, 50, 5)) { OfferedInHome = offeredInHome?.Contains(id) == true }).ToArray();
        public Task<Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken)
        {
            Executions++;
            throw new InvalidOperationException("Bootstrap must only inspect metadata.");
        }
        public Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference capability, string outputJson) =>
            throw new InvalidOperationException("Bootstrap cannot parse capability output.");
    }
}
