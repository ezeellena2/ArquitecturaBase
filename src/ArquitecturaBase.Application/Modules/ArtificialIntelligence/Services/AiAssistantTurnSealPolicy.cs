using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

// The receipt of a request: recognizing a repeated one, and sealing, encrypting and adding a new one. The acceptance holds the locks.
internal sealed class AiAssistantTurnSealPolicy(IAiAssistantRepository repository, IAiAssistantRequestFingerprint fingerprint,
    AiAssistantAccessGuard guard, IAiConversationProtector protector)
{
    public async Task<Result<(AiAssistantTurn Turn, long ConversationRevision)>> ReplayAsync(Guid userId, SubmitAiAssistantTurnRequest? home,
        AssistantOperationRequest? operation, string channelId, AiAssistantRequestReceipt receipt, CancellationToken ct)
    {
        var existing = await repository.GetTurnAsync(receipt.TurnId, ct);
        var matches = home is not null ? fingerprint.Matches(userId, home, receipt.KeyId, receipt.Fingerprint)
            : fingerprint.Matches(operation!, receipt.KeyId, receipt.Fingerprint) || MatchesSealed(operation!, existing, receipt);
        if (!matches) return AiAssistantErrors.RequestReused;
        var previousConversation = await repository.GetConversationAsync(userId, receipt.ConversationId, ct);
        if (existing is null || previousConversation is null || previousConversation.ChannelId != channelId) return AiAssistantErrors.NotFound;
        return (existing, previousConversation.Revision);
    }

    // I4: a channel that rebuilds the request after a deployment that raised a version replays it with the sealed one, and with the
    // registered ones of what the seal left out (I4, review).
    private bool MatchesSealed(AssistantOperationRequest operation, AiAssistantTurn? existing, AiAssistantRequestReceipt receipt) =>
        guard.ReadSeal(existing?.ExecutionProfileJson) is { IsSuccess: true } captured && guard.Replays(operation.Context, captured.Value.ChannelContext)
            .Any(context => fingerprint.Matches(operation with { Context = context }, receipt.KeyId, receipt.Fingerprint));

    public async Task<Result<(AiAssistantTurn Turn, long ConversationRevision)>> KeepAsync(Guid userId, SubmitAiAssistantTurnRequest? home,
        AssistantOperationRequest? operation, AiConversation? conversation, AiConnectionRow connection, AiAssistantExecutionProfileSnapshot profile,
        string culture, string timeZoneId, string? transcript, AssistantAttachmentInput? attachment, DateTime now, DateTime expiresAtUtc, int retentionDays,
        CancellationToken ct)
    {
        var requestId = home?.RequestId ?? operation!.RequestId;
        var channelId = home is not null ? "home" : operation!.Context.ChannelId;
        // A Home turn that named a reading seals which one, so its copy is shown on this turn and not on those that inherit it.
        var snapshot = home?.DocumentRequestId is not null ? profile with { DocumentRequestId = home.DocumentRequestId } : profile;
        if (conversation is null)
        {
            conversation = AiConversation.Create(userId, now, channelId);
            repository.AddConversation(conversation);
        }
        var ordinal = await repository.CountTurnsAsync(conversation.Id, ct) + 1;
        var turn = AiAssistantTurn.Create(userId, conversation.Id, requestId, ordinal, "", culture,
            timeZoneId, connection.Provider, guard.Model(snapshot, connection)!, connection.TurnRevision, now, expiresAtUtc, channelId, operation?.Context.ChannelConversationId);
        var sealedProfile = turn.SealExecutionProfile(JsonSerializer.Serialize(snapshot, AiAssistantResponsePolicy.JsonOptions),
            AiAssistantChannelPolicy.IsTechnical(snapshot.Purpose));
        if (sealedProfile.IsFailure) return sealedProfile.Error;
        var question = operation?.Audio is { } audio ? JsonSerializer.Serialize(audio, AiAssistantResponsePolicy.JsonOptions)
            : operation?.Document is { } document ? AiAssistantDocumentPolicy.Serialize(document)
            : home?.NormalizedQuestion ?? operation!.Text.Trim().Replace("\r\n", "\n", StringComparison.Ordinal);
        turn.ProtectQuestion(protector.Protect(userId, conversation.Id, turn.Id, "question", turn.PayloadRevision, question));
        if (transcript is not null)
            turn.AttachAudio(home!.AudioRequestId!.Value, protector.Protect(userId, conversation.Id, turn.Id, "transcript", turn.PayloadRevision, transcript));
        if (attachment is not null)
            turn.Attach(attachment.StorageKey, attachment.Sha256, attachment.Size, protector.Protect(userId, conversation.Id, turn.Id,
                AiAssistantAttachmentPolicy.Purpose, turn.PayloadRevision, AiAssistantAttachmentPolicy.Serialize(attachment)));
        conversation.Touch(now);
        repository.AddTurn(turn);
        var hash = home is not null ? fingerprint.Create(userId, home, fingerprint.ActiveKeyId) : fingerprint.Create(operation!, fingerprint.ActiveKeyId);
        repository.AddReceipt(AiAssistantRequestReceipt.Create(userId, requestId, hash, fingerprint.ActiveKeyId, conversation.Id, turn.Id, now,
            now.AddDays(retentionDays), channelId, snapshot.Purpose == AiAssistantPurpose.NormalizeAudio, snapshot.Purpose == AiAssistantPurpose.ReadDocument));
        return (turn, conversation.Revision);
    }
}
