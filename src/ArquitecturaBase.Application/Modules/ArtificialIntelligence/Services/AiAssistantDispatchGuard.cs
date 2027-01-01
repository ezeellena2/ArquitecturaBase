using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiAssistantDispatchGuard(IAiAssistantRepository repository, IAiConnectionRepository connections,
    IAiConnectionReader connectionReader, AiAssistantAccessGuard guard, AiAssistantCapabilityCatalogPolicy catalog)
{
    public async Task LockInstallationAsync(CancellationToken ct)
    {
        await connections.LockAsync(ct);
        await repository.LockBudgetAsync(ct);
    }
    public async Task ReserveSourcesAsync(AiAssistantTurn turn, CancellationToken ct)
    {
        var conversation = await repository.GetConversationAsync(turn.OwnerUserId, turn.ConversationId, ct);
        var profile = AiAssistantChannelPolicy.Read(turn.ExecutionProfileJson);
        if (profile.IsFailure || conversation is null) return;
        foreach (var reference in profile.Value.ChannelContext.AllowedCapabilities)
            if (catalog.Find(reference) is { ExternalToolFamily: false } definition)
                conversation.RequirePermissions(definition.RequiredPermissions.Actor);
        // External offers require their permissions in the turn seal. The conversation inherits them only with a protected observation.
    }

    // I4: a pending turn sealed with a value this version does not know is left for the version that knows it; if none takes it, it expires
    // without an attempt and gives its quota back (I1). A provider it does not know is the same (I4, the provider).
    public bool Understands(AiAssistantTurn turn) =>
        AiProviders.IsSupported(turn.Provider) && !AiAssistantAccessGuard.IsUnknown(guard.ReadSeal(turn.ExecutionProfileJson));

    public async Task LockAsync(AiAssistantClaimResponse claim, CancellationToken ct)
    {
        await connections.LockAsync(ct);
        await repository.LockBudgetAsync(ct);
        await repository.LockActorAsync(claim.OwnerUserId, ct);
        await repository.LockConversationAsync(claim.ConversationId, ct);
    }

    public async Task<Error?> ValidateAsync(AiAssistantTurn turn, CancellationToken ct, AiAssistantExecutionContextResponse? completion = null)
    {
        var conversation = await repository.GetConversationAsync(turn.OwnerUserId, turn.ConversationId, ct);
        if (conversation is null) return AiAssistantErrors.NotFound;
        var profile = AiAssistantChannelPolicy.Read(turn.ExecutionProfileJson);
        // A seal it does not understand is its own failure, never lost permissions that invite deleting a sound conversation (I4).
        if (profile.IsFailure) return profile.Error;
        if (!AiAssistantChannelPolicy.Matches(profile.Value, turn.OwnerUserId, conversation.ChannelId, turn.Culture, turn.TimeZoneId))
            return AiAssistantErrors.ContentBlocked;
        var actor = await guard.AuthorizeCapturedAsync(profile.Value.ChannelContext, ct);
        if (actor.IsFailure) return actor.Error;
        if (!await guard.CanReadAsync(turn.OwnerUserId, conversation.RequiredPermissions, ct)) return AiAssistantErrors.ContentBlocked;
        if (profile.Value.Purpose == AiAssistantPurpose.Interpret)
        {
            if (AiAssistantAttachmentPolicy.Sealed(profile.Value, turn.AttachmentKey) is not { } file) return AiAssistantErrors.ContentBlocked;
            var offered = await catalog.BuildAsync(profile.Value.ChannelContext, file, ct);
            if (offered.IsFailure) return offered.Error;
            if (offered.Value.Capabilities.Count != profile.Value.ChannelContext.AllowedCapabilities.Count ||
                offered.Value.Preloaded.Count != (profile.Value.ChannelContext.PreloadedCapabilities?.Count ?? 0)) return AiAssistantErrors.ContentBlocked;
        }
        var connection = await connectionReader.FindAsync(ct);
        if (connection.TurnRevision != turn.ConnectionRevision || connection.Provider != turn.Provider ||
            profile.Value.Purpose == AiAssistantPurpose.Interpret && connection.Model != turn.Model) return AiAssistantErrors.ConnectionChanged;
        if (!connection.Enabled || connection.ProtectedApiKey is null || !guard.IsProfileQualified(profile.Value, connection) ||
            guard.Model(profile.Value, connection) != turn.Model) return AiAssistantErrors.Unavailable;
        if (completion?.Claim.ContinuingPersonalRead == true && profile.Value.ChannelContext.ChannelId == "home" &&
            !await CanPublishHomeReadAsync(turn.Id, profile.Value, completion, ct))
            return AiAssistantErrors.ToolRejected;
        return null;
    }

    // Home publishes the answer here. Its receipt stays in the observations, not in the public answer.
    private async Task<bool> CanPublishHomeReadAsync(Guid turnId, AiAssistantExecutionProfileSnapshot profile,
        AiAssistantExecutionContextResponse completion, CancellationToken ct) =>
        completion.Proposals is [.., var last] && last.TurnId == turnId &&
        await catalog.CanContinuePersonalReadAsync(profile.ChannelContext, last, ct);
}
