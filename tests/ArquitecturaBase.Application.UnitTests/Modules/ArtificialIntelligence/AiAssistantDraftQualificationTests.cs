using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Files;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

// ADR 0046 (amends point 8 of ADR 0021): the model the installation chose drafts text with no qualification; the seal records the
// connection, and a turn continues only while the connection is the one it was sealed with. A turn sealed with a listed profile before
// still needs that profile qualified to draft.
public sealed class AiAssistantDraftQualificationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly AiConnectionRow Connection = new(AiProvider.DeepSeek, "deepseek-flash", "cipher-key", true, 3);

    private sealed record Host(AiAssistantAccessGuard Guard, AssistantChannelContext Channel, NoConnectionChecks Checks);

    private static Host Create(bool legacyQualified = false)
    {
        var users = new InMemoryUserAccounts();
        var actor = users.AddUser("draft-qualification-fiction@example.test");
        var permissions = new FakePermissionService();
        permissions.Permissions[actor.Id] = [];
        var source = new PreparedAssistantCapabilitySource([
            PreparedAssistantCapabilitySource.Definition("fictional.exact-reply", 1, AssistantCapabilityKind.Proposal),
            PreparedAssistantCapabilitySource.Definition("fictional.drafted-reply", 1, AssistantCapabilityKind.Proposal) with { DraftsText = true }]);
        var catalog = new AiAssistantCapabilityCatalogPolicy([source], permissions);
        var limits = new AiAssistantLimits();
        var checks = new NoConnectionChecks();
        AiAssistantModelProfile[] legacy = [new(AiProvider.DeepSeek, "deepseek-flash", limits.ContextBytes, true, true)
            { Id = "draft-fixture", Version = 1, QualifiedToDraft = legacyQualified }];
        var guard = new AiAssistantAccessGuard(users, permissions, new AiAssistantTextProfilePolicy(legacy, limits, checks),
            new FakeCurrentUser { UserId = actor.Id }, catalog, new([], [], new MemoryPrivateFileStore()), FictionalCredentials.Policy);
        var channel = new AssistantChannelContext("fixture-draft", actor.Id, actor.Id, "es", "UTC", new([], []),
            [new("fictional.exact-reply", 1), new("fictional.drafted-reply", 1)], [new("assistant_proposal", 2)])
            { InteractionMode = AssistantInteractionMode.Assistant };
        return new(guard, channel, checks);
    }

    [Fact]
    public async Task Any_chosen_model_seals_the_drafting_capability_with_the_neutral_connection_profile()
    {
        var host = Create();

        var captured = await host.Guard.CaptureOperationProfileAsync(Connection, host.Channel, DateTime.UnixEpoch, AssistantAttachmentKind.None, Ct);

        Assert.True(captured.IsSuccess);
        Assert.Equal(["fictional.exact-reply", "fictional.drafted-reply"], captured.Value.ChannelContext.AllowedCapabilities.Select(capability => capability.Id));
        Assert.Equal(("connection", 1), (captured.Value.ModelProfileId, captured.Value.ModelProfileVersion));
        Assert.Equal(new AiAssistantSealedConnection("chat-completions", "DeepSeek", "deepseek-flash", 3, "unknown"), captured.Value.Connection);
        Assert.True(host.Guard.IsProfileQualified(captured.Value, Connection));
    }

    [Fact]
    public async Task Tool_calling_is_sealed_as_observed_only_after_a_passed_check_of_the_same_revision()
    {
        var host = Create();
        var check = AiConnectionCheck.Start(Guid.NewGuid(), Guid.NewGuid(), AiProvider.DeepSeek, "deepseek-flash", null, 3, DateTime.UnixEpoch);
        check.Complete(AiConnectionCheckStep.Passed, AiConnectionCheckStep.Passed, AiConnectionCheckStep.Passed, null, 1, 1, DateTime.UnixEpoch);
        host.Checks.Latest = check;

        var observed = await host.Guard.CaptureOperationProfileAsync(Connection, host.Channel, DateTime.UnixEpoch, AssistantAttachmentKind.None, Ct);
        var later = await host.Guard.CaptureOperationProfileAsync(Connection with { Revision = 4 }, host.Channel, DateTime.UnixEpoch, AssistantAttachmentKind.None, Ct);

        Assert.Equal("observed", observed.Value.Connection!.Tools);
        Assert.Equal("unknown", later.Value.Connection!.Tools);
    }

    [Fact]
    public async Task A_sealed_turn_stops_once_the_connection_changed()
    {
        var host = Create();
        var captured = (await host.Guard.CaptureOperationProfileAsync(Connection, host.Channel, DateTime.UnixEpoch, AssistantAttachmentKind.None, Ct)).Value;

        Assert.False(host.Guard.IsProfileQualified(captured, Connection with { Model = "deepseek-v4-pro" }));
        Assert.False(host.Guard.IsProfileQualified(captured, Connection with { Revision = 4 }));
        Assert.False(host.Guard.IsProfileQualified(captured, Connection with { Provider = AiProvider.OpenAICompatible }));
        Assert.False(host.Guard.IsProfileQualified(captured with { Connection = null }, Connection));
        Assert.False(host.Guard.IsProfileQualified(captured with { ModelProfileVersion = 2 }, Connection));
    }

    [Fact]
    public async Task A_connection_without_a_model_or_with_an_unknown_provider_seals_nothing()
    {
        var host = Create();

        var withoutModel = await host.Guard.CaptureOperationProfileAsync(Connection with { Model = "" }, host.Channel, DateTime.UnixEpoch, AssistantAttachmentKind.None, Ct);
        var unknown = await host.Guard.CaptureOperationProfileAsync(Connection with { Provider = AiProviders.Unsupported }, host.Channel, DateTime.UnixEpoch, AssistantAttachmentKind.None, Ct);

        Assert.Equal(AiAssistantErrors.Unavailable, withoutModel.Error);
        Assert.Equal(AiAssistantErrors.Unavailable, unknown.Error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_turn_sealed_with_a_listed_profile_before_still_needs_it_qualified_to_draft(bool qualified)
    {
        var host = Create(qualified);
        var sealedProfile = new AiAssistantExecutionProfileSnapshot("draft-fixture", 1, "capabilities-v1", 1, host.Channel);
        Assert.Equal(qualified, host.Guard.IsProfileQualified(sealedProfile, Connection));
        var exactOnly = sealedProfile with { ChannelContext = host.Channel with { AllowedCapabilities = [new("fictional.exact-reply", 1)] } };
        Assert.True(host.Guard.IsProfileQualified(exactOnly, Connection));
    }
}
