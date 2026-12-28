using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiAssistantTurnCheckPolicy(IAiAssistantReader reader, IAiConnectionReader connections, AiAssistantAccessGuard guard,
    AiAssistantResponsePolicy responsePolicy, AiConnectionCandidatePolicy credentialPolicy, AiAssistantCapabilityCatalogPolicy capabilities, TimeProvider timeProvider)
{
    // Whether the turn, the person, the connection and the seal still hold. What was asked is decrypted last, once everything else does.
    public async Task<Result<CheckedTurn>> CheckAsync(AiAssistantClaimResponse claim, CancellationToken cancellationToken)
    {
        var turn = await reader.FindTurnAsync(claim.TurnId, cancellationToken);
        if (turn is null || turn.OwnerUserId != claim.OwnerUserId || turn.Fence != claim.Fence || turn.State != AiAssistantTurnState.Running)
            return AiAssistantErrors.FenceRejected;
        var profile = AiAssistantChannelPolicy.Read(turn.ExecutionProfileJson);
        // A seal it does not understand is its own failure, never lost permissions that invite deleting a sound conversation (I4).
        if (profile.IsFailure) return profile.Error;
        if (!AiAssistantChannelPolicy.Matches(profile.Value, claim.OwnerUserId, turn.ChannelId, turn.Culture, turn.TimeZoneId))
            return AiAssistantErrors.ContentBlocked;
        var actor = await guard.AuthorizeCapturedAsync(profile.Value.ChannelContext, cancellationToken);
        if (actor.IsFailure) return actor.Error;
        if (!await guard.CanReadAsync(claim.OwnerUserId, turn.RequiredPermissions, cancellationToken)) return AiAssistantErrors.ContentBlocked;
        if (turn.ContentExpiresAtUtc <= timeProvider.GetUtcNow().UtcDateTime || turn.ProtectedQuestion is null) return AiAssistantErrors.Expired;
        var connection = await connections.FindAsync(cancellationToken);
        if (CheckConnection(turn, profile.Value, connection) is { } rejected) return rejected;
        // The catalog is decided again for the kind of file sealed with it, without decrypting the file; a kind sealed without a file is
        // an invalid seal, as in the dispatch guard.
        var file = AiAssistantAttachmentPolicy.Sealed(profile.Value, turn.AttachmentKey);
        if (file is null) return AiAssistantErrors.ContentBlocked;
        Result<AiAssistantCapabilityCatalogResponse> offered = AiAssistantChannelPolicy.IsTechnical(profile.Value.Purpose)
            ? new AiAssistantCapabilityCatalogResponse([], [], profile.Value.ChannelContext.RequiredPermissions)
            : await capabilities.BuildAsync(profile.Value.ChannelContext, file.Value, cancellationToken);
        if (offered.IsFailure) return offered.Error;
        if (offered.Value.Capabilities.Count != profile.Value.ChannelContext.AllowedCapabilities.Count ||
            offered.Value.Preloaded.Count != (profile.Value.ChannelContext.PreloadedCapabilities?.Count ?? 0)) return AiAssistantErrors.ContentBlocked;
        var credential = credentialPolicy.Reveal(connection.Scope, connection.ProtectedApiKey);
        // I7, review: a key that became unreadable after acceptance closes the turn as unavailable, a text the person can act on; the one
        // that sends to «Reemplazar clave» is for the models catalog and the connection test.
        if (credential.IsFailure) return AiAssistantErrors.Unavailable;
        var question = RevealQuestion(turn, turn.ProtectedQuestion);
        if (question is null) return AiAssistantErrors.ContentUnavailable;
        return new CheckedTurn(turn, profile.Value, connection, file.Value, offered.Value, credential.Value, question);
    }

    private Error? CheckConnection(AiAssistantTurnRow turn, AiAssistantExecutionProfileSnapshot profile, AiConnectionRow connection)
    {
        if (connection.TurnRevision != turn.ConnectionRevision || connection.Provider != turn.Provider ||
            profile.Purpose == AiAssistantPurpose.Interpret && connection.Model != turn.Model) return AiAssistantErrors.ConnectionChanged;
        if (!connection.Enabled || connection.ProtectedApiKey is null || !guard.IsProfileQualified(profile, connection) ||
            guard.Model(profile, connection) != turn.Model) return AiAssistantErrors.Unavailable;
        return null;
    }

    // What was written and then what was said; null when either cannot be decrypted.
    private string? RevealQuestion(AiAssistantTurnRow turn, string protectedQuestion)
    {
        var question = responsePolicy.Reveal(turn, "question", protectedQuestion);
        if (question is null) return null;
        if (turn.ProtectedTranscript is { } protectedTranscript)
        {
            var transcript = responsePolicy.Reveal(turn, "transcript", protectedTranscript);
            if (transcript is null) return null;
            question = AiAssistantAudioPolicy.Spoken(question, transcript);
        }
        return question;
    }

    internal sealed record CheckedTurn(AiAssistantTurnRow Turn, AiAssistantExecutionProfileSnapshot Profile, AiConnectionRow Connection,
        AssistantAttachmentKind File, AiAssistantCapabilityCatalogResponse Offered, string ApiKey, string Question)
    {
        public override string ToString() => "CheckedTurn { content: [REDACTED] }";
    }
}
