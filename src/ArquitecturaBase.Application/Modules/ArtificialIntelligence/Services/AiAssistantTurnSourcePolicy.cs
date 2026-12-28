using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

// What a new turn takes from what is already kept, and until when it lasts. It runs under the locks of the acceptance.
internal sealed class AiAssistantTurnSourcePolicy(IAiAssistantRepository repository, AiAssistantAccessGuard guard,
    AiAssistantResponsePolicy responsePolicy, IAiConversationProtector protector, AiAssistantLimits limits)
{
    // What a Home turn names: the text of its dictation and its read document, which needs until when Home content is kept.
    public async Task<Result<(string? Transcript, AssistantAttachmentInput? Document)>> NamedAsync(Guid userId, SubmitAiAssistantTurnRequest? home,
        DateTime? homeContentExpiresAtUtc, DateTime nowUtc, CancellationToken ct)
    {
        string? transcript = null;
        if (home?.AudioRequestId is { } audioRequestId)
        {
            var heard = await TranscriptAsync(userId, audioRequestId, nowUtc, ct);
            if (heard.IsFailure) return heard.Error;
            transcript = heard.Value;
        }
        AssistantAttachmentInput? homeDocument = null;
        if (home?.DocumentRequestId is { } documentRequestId)
        {
            var read = await DocumentAsync(userId, documentRequestId, homeContentExpiresAtUtc!.Value, nowUtc, ct);
            if (read.IsFailure) return read.Error;
            homeDocument = read.Value;
        }
        return (transcript, homeDocument);
    }

    // RC1-A: Home content, and its receipt, keep the administrator's days; another channel's, the ceiling bounded by its message.
    public int RetentionDays(string channelId, AiConnectionRow connection) =>
        AiAssistantChannelPolicy.IsHome(channelId) ? connection.HomeRetentionDays(limits.RetentionDays) : limits.RetentionDays;

    // The turn keeps its content no longer than its sources: the channel's message, the audio or document and its own file.
    public static DateTime ExpiresAt(AssistantOperationRequest? operation, AssistantAttachmentInput? attachment, DateTime expiresAtUtc)
    {
        if (operation is not null && operation.ContentExpiresAtUtc < expiresAtUtc) expiresAtUtc = operation.ContentExpiresAtUtc;
        if (operation?.Audio is { } source && source.ExpiresAtUtc < expiresAtUtc) expiresAtUtc = source.ExpiresAtUtc;
        if (operation?.Document is { } copy && copy.ExpiresAtUtc < expiresAtUtc) expiresAtUtc = copy.ExpiresAtUtc;
        if (attachment is not null && attachment.ExpiresAtUtc < expiresAtUtc) expiresAtUtc = attachment.ExpiresAtUtc;
        return expiresAtUtc;
    }

    // Only after the cheap refusals, under the lock of its conversation, a turn without a file of its own reads the conversation's;
    // one that expires on its own bounds the turn.
    public async Task<Result<(AssistantAttachmentInput? Attachment, DateTime ExpiresAtUtc)>> WithInheritedAsync(Guid userId, AiConversation? conversation,
        AssistantAttachmentInput? attachment, DateTime nowUtc, DateTime expiresAtUtc, CancellationToken ct)
    {
        if (attachment is null && conversation is not null)
        {
            var inherited = await InheritedAttachmentAsync(userId, conversation.Id, nowUtc, expiresAtUtc, ct);
            if (inherited.IsFailure) return inherited.Error;
            attachment = inherited.Value;
            if (attachment is not null && attachment.ExpiresAtUtc < expiresAtUtc) expiresAtUtc = attachment.ExpiresAtUtc;
        }
        return (attachment, expiresAtUtc);
    }

    // A channel message that continues its previous operation joins that engine conversation, like Home: a completed interpretation of
    // the same people and channel conversation, while its content lasts and its reserve is readable. Later turns may have come after it
    // (one the channel replaced, a question): the channel decides which proposal is current, and the new turn goes at the end once no
    // operation of the conversation is active.
    public async Task<Result<AiConversation>> ContinueAsync(AssistantChannelContext context, Guid previousRequestId, DateTime nowUtc, CancellationToken ct)
    {
        var receipt = await repository.GetReceiptAsync(context.ActorUserId, previousRequestId, ct);
        if (receipt is null) return AiAssistantErrors.NotFound;
        await repository.LockConversationAsync(receipt.ConversationId, ct);
        var conversation = await repository.GetConversationAsync(context.ActorUserId, receipt.ConversationId, ct);
        var previous = await repository.GetTurnAsync(receipt.TurnId, ct);
        if (conversation is null || previous is null || conversation.ChannelId != context.ChannelId || previous.State != AiAssistantTurnState.Completed)
            return AiAssistantErrors.NotFound;
        // I4, review: a value this version does not know is not «not found»; the capabilities do not matter, the new turn seals its own.
        var captured = AiAssistantChannelPolicy.Read(previous.ExecutionProfileJson);
        if (AiAssistantAccessGuard.IsUnknown(captured)) return captured.Error;
        if (captured.IsFailure || captured.Value.Purpose != AiAssistantPurpose.Interpret ||
            !AiAssistantChannelPolicy.SameConversation(context, captured.Value.ChannelContext)) return AiAssistantErrors.NotFound;
        if (previous.ContentExpiresAtUtc <= nowUtc || previous.ProtectedQuestion is null) return AiAssistantErrors.Expired;
        if (!await guard.CanReadAsync(context.ActorUserId, conversation.RequiredPermissions, ct)) return AiAssistantErrors.ContentBlocked;
        return conversation;
    }

    // A turn without a file of its own keeps its conversation's, a spreadsheet or a document: the one of the latest turn that has a file,
    // while that turn keeps its content; a replaced one never comes back, and the new turn seals it again. A Home copy stays while a turn has it,
    // so it takes the new turn's expiry and inheriting never ends with the first turn; any other copy expires on its own.
    private async Task<Result<AssistantAttachmentInput?>> InheritedAttachmentAsync(Guid userId, Guid conversationId, DateTime nowUtc,
        DateTime contentExpiresAtUtc, CancellationToken ct)
    {
        var latest = await repository.FindLatestAttachmentAsync(conversationId, ct);
        if (latest?.ProtectedAttachment is not { } protectedAttachment || latest.ContentExpiresAtUtc <= nowUtc)
            return Result.Success<AssistantAttachmentInput?>(null);
        var plaintext = protector.Unprotect(userId, conversationId, latest.TurnId, AiAssistantAttachmentPolicy.Purpose, latest.PayloadRevision,
            protectedAttachment);
        // I8, review: one that cannot be decrypted is left out like an expired one, with the ids in the log, so the conversation goes on;
        // one that decrypts and does not read still fails.
        if (plaintext is null)
        {
            responsePolicy.UnreadableTurns(1, latest.TurnId, conversationId);
            return Result.Success<AssistantAttachmentInput?>(null);
        }
        var attachment = AiAssistantAttachmentPolicy.Read(plaintext);
        if (attachment is null) return AiAssistantErrors.ContentUnavailable;
        if (AiAssistantHomeAttachmentPolicy.TryParseKey(attachment.StorageKey, out _))
            return Result.Success<AssistantAttachmentInput?>(attachment with { ExpiresAtUtc = contentExpiresAtUtc });
        return Result.Success<AssistantAttachmentInput?>(attachment.ExpiresAtUtc > nowUtc ? attachment : null);
    }

    // The text of a dictated Home turn comes from its completed normalization of the same person, never from the browser (IA4).
    private async Task<Result<string>> TranscriptAsync(Guid userId, Guid audioRequestId, DateTime nowUtc, CancellationToken ct)
    {
        var receipt = await repository.GetReceiptAsync(userId, audioRequestId, ct);
        if (receipt is null) return AiAssistantErrors.NotFound;
        var conversation = await repository.GetConversationAsync(userId, receipt.ConversationId, ct);
        var normalization = await repository.GetTurnAsync(receipt.TurnId, ct);
        if (conversation?.ChannelId != AiAssistantChannelPolicy.HomeAudioChannelId || normalization is null || normalization.OwnerUserId != userId)
            return AiAssistantErrors.NotFound;
        if (normalization.State != AiAssistantTurnState.Completed) return AiAssistantErrors.ContentUnavailable;
        if (normalization.ContentExpiresAtUtc <= nowUtc || normalization.ProtectedAnswer is null) return AiAssistantErrors.Expired;
        var json = protector.Unprotect(userId, normalization.ConversationId, normalization.Id, "answer", normalization.PayloadRevision, normalization.ProtectedAnswer);
        return json is not null && AiAssistantAudioPolicy.ReadNormalized(json, AiAssistantAudioPolicy.MaximumTranscriptCharacters) is { } audio
            ? audio.Text : AiAssistantErrors.ContentUnavailable;
    }

    // The document of a Home turn comes from its completed reading of the same person, never from the browser (Stage 3): the descriptor of
    // the copy and the whole reading, attached as the turn's own file. A Home copy stays while a turn has it, so it lasts as the turn.
    private async Task<Result<AssistantAttachmentInput>> DocumentAsync(Guid userId, Guid documentRequestId, DateTime homeContentExpiresAtUtc, DateTime nowUtc,
        CancellationToken ct)
    {
        var receipt = await repository.GetReceiptAsync(userId, documentRequestId, ct);
        if (receipt is null) return AiAssistantErrors.NotFound;
        var conversation = await repository.GetConversationAsync(userId, receipt.ConversationId, ct);
        var reading = await repository.GetTurnAsync(receipt.TurnId, ct);
        if (conversation?.ChannelId != AiAssistantChannelPolicy.HomeDocumentChannelId || reading is null || reading.OwnerUserId != userId)
            return AiAssistantErrors.NotFound;
        if (reading.State != AiAssistantTurnState.Completed) return AiAssistantErrors.ContentUnavailable;
        if (reading.ContentExpiresAtUtc <= nowUtc || reading.ProtectedQuestion is null || reading.ProtectedAnswer is null) return AiAssistantErrors.Expired;
        var descriptor = AiAssistantDocumentPolicy.ReadDescriptor(protector.Unprotect(userId, reading.ConversationId, reading.Id, "question",
            reading.PayloadRevision, reading.ProtectedQuestion));
        var answer = protector.Unprotect(userId, reading.ConversationId, reading.Id, "answer", reading.PayloadRevision, reading.ProtectedAnswer);
        return descriptor is not null && answer is not null && AiAssistantDocumentPolicy.ReadStored(answer) is { } read
            && AiAssistantHomeDocumentPolicy.Attachment(documentRequestId, descriptor, read, homeContentExpiresAtUtc) is { } attachment
            ? attachment
            // N27: a reading a newer version wrote is left for the copy that knows it.
            : descriptor is not null && answer is not null ? AiAssistantDocumentPolicy.Unread(answer) : AiAssistantErrors.ContentUnavailable;
    }
}
