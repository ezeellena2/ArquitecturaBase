using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Channels.SystemQueries;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging.Abstractions;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Files;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

public sealed partial class AiAssistantDispatchServiceTests
{
    [Fact]
    public async Task Beginning_a_Home_provider_step_does_not_reserve_unoffered_foreign_sources()
    {
        var host = new Host();
        host.Permissions.Permissions[host.Store.Turn.OwnerUserId] = [ArtificialIntelligencePermissions.AssistantUse, "users.read", "roles.read", "fixture.foreign.read"];
        var limits = new AiAssistantLimits();
        var foreign = new ForeignCatalogSource();
        var catalog = new AiAssistantCapabilityCatalogPolicy([host.Source, foreign], host.Permissions);
        var guard = new AiAssistantAccessGuard(host.Users, host.Permissions, new AiAssistantTextProfilePolicy([new(AiProvider.OpenAI, "model", limits.ContextBytes, true, true) {Id="home"}], limits, NoConnectionChecks.Instance), new FakeCurrentUser { UserId = host.Store.Turn.OwnerUserId }, catalog, new([], [], new MemoryPrivateFileStore()), FictionalCredentials.Policy);
        var service = new AiAssistantDispatchService(host.Store, host.Work,
            new AiAssistantDispatchGuard(host.Store, host.Store, host.Store, guard, catalog),
            new Protector(), limits, host.Clock, NullLogger<AiAssistantDispatchService>.Instance, host.CompletionSignal);
        var result = await service.BeginProviderStepAsync(host.Claim, Ct);
        Assert.True(result.IsSuccess);
        Assert.True(result.Value);
        Assert.Equal(new[] { "roles.read", "users.read" }, host.Store.Conversation.RequiredPermissions);
        Assert.Equal(0, foreign.Executions);
    }

    [Fact]
    public async Task An_external_offer_requires_its_permission_for_history_only_when_a_result_is_recorded()
    {
        var family = new AssistantCapabilityReference("external.family", 1);
        var offer = new AssistantExternalToolOffer(family, "external_123", "Read the public catalog.",
            """{"type":"object","properties":{},"required":[],"additionalProperties":false}""", "catalog.read", "approved-selection");
        var host = new Host(externalTool: offer);
        var began = await host.Service.BeginProviderStepAsync(host.Claim, Ct);
        Assert.True(began.Value);
        Assert.Contains(offer.RequiredPermission, host.Profile.ChannelContext.RequiredPermissions.Actor);
        Assert.DoesNotContain(offer.RequiredPermission, host.Store.Conversation.RequiredPermissions);

        var observed = new AiAssistantObservedTool(1, "call", family.Id, family.Version, [offer.RequiredPermission], null,
            """{"state":"complete","trust":"external-untrusted"}""", 48)
            { ObservedAtUtc = host.Clock.GetUtcNow().UtcDateTime };
        var context = host.Context() with { ToolCalls = 1, ToolBytes = observed.Bytes };
        var recorded = await host.Service.RecordProgressAsync(host.Claim, new(context, null, [observed], new(10, 2)), Ct);
        Assert.True(recorded.IsSuccess);
        Assert.Contains(offer.RequiredPermission, host.Store.Conversation.RequiredPermissions);
        Assert.Equal(family.Id, Assert.Single(host.Store.Tools).ToolId);
    }

    private sealed class ForeignCatalogSource : IAssistantCapabilitySource
    {
        public int Executions { get; private set; }
        public IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; } = [new("fixture.foreign", 1,
            AssistantCapabilityKind.Read, "foreign",
            """{"type":"object","properties":{},"required":[],"additionalProperties":false}""",
            SystemQueryCapabilityCodec.OutputSchemaJson, new(["fixture.foreign.read"], []), new(4096, 16384, 50, 5))];
        public Task<Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken)
        {
            Executions++;
            throw new InvalidOperationException("Reserving a step cannot execute sources.");
        }
        public Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference capability, string outputJson) =>
            throw new InvalidOperationException("Reserving a step cannot parse capability output.");
    }
}
