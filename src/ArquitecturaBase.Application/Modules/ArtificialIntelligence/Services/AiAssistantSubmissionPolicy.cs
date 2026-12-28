using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiAssistantSubmissionPolicy(IAiAssistantRepository repository, AiAssistantAdmissionPolicy admission,
    IAiConnectionReader connectionReader, AiAssistantAccessGuard guard, AiAssistantLimits limits,
    AiAssistantResponsePolicy responsePolicy, AiAssistantTurnSourcePolicy sources, AiAssistantTurnSealPolicy seals)
{
    internal int TurnTimeoutSeconds => limits.TurnTimeoutSeconds;

    public Task<Result<AiAssistantTurnAcceptedResponse>> AcceptAsync(Guid userId, SubmitAiAssistantTurnRequest request, CancellationToken ct) =>
        AcceptCoreAsync(userId, request, null, ct);

    /// <summary>
    /// RC1-A: until when Home content (a turn, its recording, its reading or its file) is kept: the days the administrator saved with
    /// the connection, never beyond the installation's ceiling, read on every acceptance.
    /// </summary>
    public async Task<DateTime> HomeContentExpiresAtAsync(DateTime nowUtc, CancellationToken ct) =>
        nowUtc.AddDays((await connectionReader.FindAsync(ct)).HomeRetentionDays(limits.RetentionDays));

    public async Task<Result<AssistantOperationAcceptedResponse>> AcceptAsync(AssistantOperationRequest request, CancellationToken ct)
    {
        var result = await AcceptCoreAsync(request.Context.ActorUserId, null, request, ct);
        return result.IsFailure ? result.Error : new AssistantOperationAcceptedResponse(result.Value.RequestId, result.Value.State, limits.TurnTimeoutSeconds);
    }

    public async Task<Result> CancelAsync(AssistantChannelContext context, Guid requestId, CancellationToken ct)
    {
        if (context.ChannelId == "home" || requestId == Guid.Empty) return AiAssistantErrors.NotFound;
        await repository.LockBudgetAsync(ct);
        await repository.LockActorAsync(context.ActorUserId, ct);
        var receipt = await repository.GetReceiptAsync(context.ActorUserId, requestId, ct);
        if (receipt is null) return Result.Success();
        await repository.LockConversationAsync(receipt.ConversationId, ct);
        var conversation = await repository.GetConversationAsync(context.ActorUserId, receipt.ConversationId, ct);
        var turn = await repository.GetTurnAsync(receipt.TurnId, ct);
        if (turn is null || conversation?.ChannelId != context.ChannelId || turn.ChannelId != context.ChannelId)
            return AiAssistantErrors.NotFound;
        // I4: a value this version does not know is not «not found». With the channel and the person compared in clear, the cancellation
        // is recorded without the seal, which reveals nothing, so the version that knows it never runs it (I4, review).
        var captured = guard.ReadSeal(turn.ExecutionProfileJson);
        if (AiAssistantAccessGuard.IsUnknown(captured))
        {
            turn.RequestCancellation(responsePolicy.ServerNowUtc);
            return Result.Success();
        }
        if (captured.IsFailure || !AiAssistantChannelPolicy.Matches(captured.Value, turn.OwnerUserId, context.ChannelId, turn.Culture, turn.TimeZoneId) ||
            !guard.SameScope(context, captured.Value.ChannelContext)) return AiAssistantErrors.NotFound;
        turn.RequestCancellation(responsePolicy.ServerNowUtc);
        return Result.Success();
    }

    public Error? ValidateOperation(AssistantOperationRequest request) => AiAssistantOperationRulesPolicy.Validate(request, limits);

    // I14: before a Home file is read or kept, the acceptance's refusals that need neither the file nor a lock (the person's and the
    // installation's quotas and the capacity), with the same error and retryAfter. It only saves work: the acceptance still decides.
    public async Task<Error?> PrecheckAsync(Guid userId, string channelId, AiAssistantPurpose purpose, CancellationToken ct) =>
        await admission.RefusalAsync(userId, channelId, purpose == AiAssistantPurpose.NormalizeAudio, purpose == AiAssistantPurpose.ReadDocument,
            responsePolicy.ServerNowUtc, ct, channelId == "home" ? (await connectionReader.FindAsync(ct)).HomeDailyQuota : null);

    // A recording also needs the transcription profile the acceptance captures, which only looks at its type and size.
    public async Task<Error?> PrecheckAudioAsync(AssistantChannelContext context, string mediaType, long size, CancellationToken ct)
    {
        var now = responsePolicy.ServerNowUtc;
        if (await admission.RefusalAsync(context.ActorUserId, context.ChannelId, true, false, now, ct) is { } refused) return refused;
        var profile = guard.CaptureAudioProfile(await connectionReader.FindAsync(ct), context,
            new AssistantAudioInput(string.Empty, string.Empty, mediaType, size, string.Empty, now), now);
        return profile.IsFailure ? profile.Error : null;
    }

    private async Task<Result<AiAssistantTurnAcceptedResponse>> AcceptCoreAsync(Guid userId, SubmitAiAssistantTurnRequest? home,
        AssistantOperationRequest? operation, CancellationToken ct)
    {
        var requestId = home?.RequestId ?? operation!.RequestId;
        var channelId = home is not null ? "home" : operation!.Context.ChannelId;
        if (home?.Attachment is { } homeAttachment && AiAssistantAttachmentPolicy.Validate(homeAttachment) is { } invalid) return invalid;
        // I17, review: a copy with another key ring accepts nothing, of Home or of a channel: it would encrypt with a key the other
        // copies do not have, and its worker would not take the turn.
        if (!await guard.KeyRingMatchesAsync(ct)) return AiAssistantErrors.Unavailable;
        await admission.LockAsync(ct);
        await repository.LockActorAsync(userId, ct);
        var actor = home is not null ? await guard.AuthorizeAsync(userId, ct) : await guard.AuthorizeAsync(operation!.Context, ct);
        if (actor.IsFailure) return actor.Error;
        var receipt = await repository.GetReceiptAsync(userId, requestId, ct);
        var now = responsePolicy.ServerNowUtc;
        if (receipt is not null)
        {
            var replayed = await seals.ReplayAsync(userId, home, operation, channelId, receipt, ct);
            return replayed.IsFailure ? replayed.Error : Accepted(replayed.Value.Turn, replayed.Value.ConversationRevision, now);
        }
        var conversation = await ConversationAsync(userId, home, operation, now, ct);
        if (conversation.IsFailure) return conversation.Error;
        return await AcceptNewAsync(userId, home, operation, channelId, actor.Value.TimeZoneId, conversation.Value, now, ct);
    }

    // The conversation the turn goes on with, already locked; null starts another one.
    private async Task<Result<AiConversation?>> ConversationAsync(Guid userId, SubmitAiAssistantTurnRequest? home, AssistantOperationRequest? operation,
        DateTime now, CancellationToken ct)
    {
        AiConversation? conversation = null;
        if (home?.ConversationId is { } conversationId)
        {
            await repository.LockConversationAsync(conversationId, ct);
            conversation = await repository.GetConversationAsync(userId, conversationId, ct);
            if (conversation is null || conversation.ChannelId != "home") return AiAssistantErrors.NotFound;
            if (conversation.Revision != home.ExpectedRevision) return AiAssistantErrors.RevisionConflict;
            if (!await guard.CanReadAsync(userId, conversation.RequiredPermissions, ct)) return AiAssistantErrors.ContentBlocked;
        }
        else if (operation?.PreviousRequestId is { } previousRequestId)
        {
            var continued = await sources.ContinueAsync(operation.Context, previousRequestId, now, ct);
            if (continued.IsFailure) return continued.Error;
            conversation = continued.Value;
        }
        return Result.Success(conversation);
    }

    private async Task<Result<AiAssistantTurnAcceptedResponse>> AcceptNewAsync(Guid userId, SubmitAiAssistantTurnRequest? home,
        AssistantOperationRequest? operation, string channelId, string actorTimeZoneId, AiConversation? conversation, DateTime now, CancellationToken ct)
    {
        var named = await sources.NamedAsync(userId, home, home?.DocumentRequestId is null ? null : await HomeContentExpiresAtAsync(now, ct), now, ct);
        if (named.IsFailure) return named.Error;
        var (transcript, homeDocument) = named.Value;
        var connection = await connectionReader.FindAsync(ct);
        if (home is not null && connection.TurnRevision != home.ExpectedConnectionRevision) return AiAssistantErrors.ConnectionChanged;
        var normalizes = operation?.Audio is not null;
        var reads = operation?.Document is not null;
        // The technical purposes take the model of their own profile: the text model's qualification does not decide them.
        if (!normalizes && !reads && guard.Availability(connection) != "available") return AiAssistantErrors.Unavailable;
        var culture = home?.Culture ?? operation!.Context.Culture;
        var timeZoneId = home is not null ? actorTimeZoneId : operation!.Context.TimeZoneId;
        var attachment = home?.Attachment ?? homeDocument ?? operation?.Attachment;
        var retentionDays = sources.RetentionDays(channelId, connection);
        var expiresAtUtc = AiAssistantTurnSourcePolicy.ExpiresAt(operation, attachment, now.AddDays(retentionDays));
        if (expiresAtUtc <= now) return AiAssistantErrors.Expired;
        if (await HasActiveTurnAsync(userId, operation, channelId, conversation, normalizes, reads, ct)) return AiAssistantErrors.ActiveTurn;
        if (await admission.RefusalAsync(userId, channelId, normalizes, reads, now, ct, connection.HomeDailyQuota) is { } refused) return refused;
        var inherited = await sources.WithInheritedAsync(userId, conversation, attachment, now, expiresAtUtc, ct);
        if (inherited.IsFailure) return inherited.Error;
        (attachment, expiresAtUtc) = inherited.Value;
        var profile = await ProfileAsync(userId, home, operation, connection, culture, timeZoneId, attachment, ct);
        if (profile.IsFailure) return profile.Error;
        var kept = await seals.KeepAsync(userId, home, operation, conversation, connection, profile.Value, culture, timeZoneId, transcript, attachment,
            now, expiresAtUtc, retentionDays, ct);
        return kept.IsFailure ? kept.Error : Accepted(kept.Value.Turn, kept.Value.ConversationRevision, now);
    }

    // Only an interpretation reserves its channel conversation; an audio or a document never takes or waits for that slot.
    private async Task<bool> HasActiveTurnAsync(Guid userId, AssistantOperationRequest? operation, string channelId, AiConversation? conversation,
        bool normalizes, bool reads, CancellationToken ct)
    {
        if (channelId != "home" && !normalizes && !reads
            && await repository.GetActiveForActorChannelAsync(userId, channelId, operation?.Context.ChannelConversationId, ct) is not null) return true;
        if (conversation is not null && await repository.GetActiveForConversationAsync(conversation.Id, ct) is not null) return true;
        return false;
    }

    private async Task<Result<AiAssistantExecutionProfileSnapshot>> ProfileAsync(Guid userId, SubmitAiAssistantTurnRequest? home,
        AssistantOperationRequest? operation, AiConnectionRow connection, string culture, string timeZoneId, AssistantAttachmentInput? attachment, CancellationToken ct)
    {
        var file = attachment?.Kind ?? AssistantAttachmentKind.None;
        return home is not null ? await guard.CaptureHomeProfileAsync(connection, userId, culture, timeZoneId, file, ct)
            : operation!.Audio is { } audioInput ? guard.CaptureAudioProfile(connection, operation.Context, audioInput, operation.OccurredAtUtc)
            : operation.Document is { } documentInput ? guard.CaptureDocumentProfile(connection, operation.Context, documentInput, operation.OccurredAtUtc)
            : await guard.CaptureOperationProfileAsync(connection, operation.Context, operation.OccurredAtUtc, file, ct);
    }

    private AiAssistantTurnAcceptedResponse Accepted(AiAssistantTurn turn, long conversationRevision, DateTime nowUtc) =>
        new(turn.ConversationId, turn.RequestId, conversationRevision, turn.Revision, AiAssistantResponsePolicy.State(turn.State),
            turn.Stage, turn.SubmittedAtUtc, nowUtc, limits.PollingAfterSeconds);
}
