using System.Text;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

public enum AiAssistantTurnState { Pending, Running, Completed, Failed, Uncertain, Canceled, Expired }

public sealed class AiAssistantTurn : Entity, IAuditable
{
    public const int MaximumExecutionProfileBytes = 16384;
    public const int MaximumAttachmentKeyLength = 500;
    private AiAssistantTurn() { }
    public Guid OwnerUserId { get; private set; }
    public string ChannelId { get; private set; } = "home";
    public Guid? ChannelConversationId { get; private set; }
    public Guid ConversationId { get; private set; }
    public AiConversation Conversation { get; private set; } = null!;
    public Guid RequestId { get; private set; }
    public int Ordinal { get; private set; }
    public AiAssistantTurnState State { get; private set; }
    public string Stage { get; private set; } = "pending";
    public long Revision { get; private set; } = 1;
    public string? ProtectedQuestion { get; private set; }
    // A Home turn dictated by audio (IA4): the normalization its transcript came from, and that transcript, sealed apart from
    // the text the person typed, so the thread shows it in gray and the model reads both.
    public Guid? AudioRequestId { get; private set; }
    public string? ProtectedTranscript { get; private set; }
    // A turn with a spreadsheet, its own or inherited from its conversation: the key of the private copy, in the clear for its
    // retention and for the next turns to inherit it, what was sent (its SHA-256 and size, kept after the purge like the usage) and
    // the copy's descriptor with the prepared sheet, sealed apart.
    public string? AttachmentKey { get; private set; }
    public string? AttachmentSha256 { get; private set; }
    public long? AttachmentSize { get; private set; }
    public string? ProtectedAttachment { get; private set; }
    public string? ProtectedAnswer { get; private set; }
    public string? ProtectedEvidences { get; private set; }
    public long PayloadRevision { get; private set; } = 1;
    public string Culture { get; private set; } = "es";
    public string TimeZoneId { get; private set; } = "UTC";
    public AiProvider Provider { get; private set; }
    public string Model { get; private set; } = string.Empty;
    public long ConnectionRevision { get; private set; }
    public string? ExecutionProfileJson { get; private set; }
    public Guid? AttemptId { get; private set; }
    public long Fence { get; private set; }
    public DateTime SubmittedAtUtc { get; private set; }
    public DateTime ContentExpiresAtUtc { get; private set; }
    public DateTime? DeadlineAtUtc { get; private set; }
    public DateTime? CancelRequestedAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }
    public int ProviderSteps { get; private set; }
    public int ToolCalls { get; private set; }
    public int ToolBytes { get; private set; }
    public long? InputTokens { get; private set; }
    public long? OutputTokens { get; private set; }
    public long? CachedInputTokens { get; private set; }
    public long? CacheWriteTokens { get; private set; }
    public decimal? AudioSeconds { get; private set; }
    public bool? IsTechnical { get; private set; }
    public bool UsageUnknown { get; private set; }
    public int ReportedUsageSteps { get; private set; }
    public string? FailureCode { get; private set; }
    /// <summary>I10: a W3C traceparent, the only form that fits.</summary>
    public const int TraceParentLength = 55;
    /// <summary>I10: the trace context of whoever submitted the turn, which the coordinator continues; none before I10 or without a trace.</summary>
    public string? TraceParent { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTime? ModifiedAtUtc { get; private set; }
    public Guid? ModifiedBy { get; private set; }

    public static AiAssistantTurn Create(Guid ownerUserId, Guid conversationId, Guid requestId, int ordinal,
        string protectedQuestion, string culture, string timeZoneId, AiProvider provider, string model,
        long connectionRevision, DateTime submittedAtUtc, DateTime expiresAtUtc, string channelId = "home", Guid? channelConversationId = null) => new()
    {
        OwnerUserId = ownerUserId, ConversationId = conversationId, ChannelId = channelId, ChannelConversationId = channelConversationId, RequestId = requestId, Ordinal = ordinal,
        ProtectedQuestion = protectedQuestion, Culture = culture, TimeZoneId = timeZoneId,
        Provider = provider, Model = model, ConnectionRevision = connectionRevision,
        SubmittedAtUtc = submittedAtUtc, ContentExpiresAtUtc = expiresAtUtc,
    };

    public Result SealExecutionProfile(string executionProfileJson, bool isTechnical = false)
    {
        if (ExecutionProfileJson is not null)
            return string.Equals(ExecutionProfileJson, executionProfileJson, StringComparison.Ordinal) ? Result.Success() : AiAssistantErrors.RevisionConflict;
        if (State != AiAssistantTurnState.Pending) return AiAssistantErrors.RevisionConflict;
        if (string.IsNullOrWhiteSpace(executionProfileJson)) return AiAssistantErrors.Invalid;
        if (Encoding.UTF8.GetByteCount(executionProfileJson) > MaximumExecutionProfileBytes) return AiAssistantErrors.LimitExceeded;
        ExecutionProfileJson = executionProfileJson;
        IsTechnical = isTechnical;
        AdvanceRevision();
        return Result.Success();
    }

    public void ProtectQuestion(string protectedQuestion) => ProtectedQuestion = protectedQuestion;

    /// <summary>I10: kept once, when the turn is accepted.</summary>
    public void RecordTrace(string traceParent)
    {
        if (traceParent is not { Length: TraceParentLength })
            throw new ArgumentException("A trace context is a W3C traceparent.", nameof(traceParent));
        TraceParent ??= traceParent;
    }

    public void AttachAudio(Guid audioRequestId, string protectedTranscript)
    {
        if (audioRequestId == Guid.Empty || string.IsNullOrEmpty(protectedTranscript))
            throw new ArgumentException("A dictated turn names its normalization and seals its transcript.");
        AudioRequestId = audioRequestId; ProtectedTranscript = protectedTranscript;
    }

    public void Attach(string attachmentKey, string sha256, long size, string protectedAttachment)
    {
        if (string.IsNullOrWhiteSpace(attachmentKey) || attachmentKey.Length > MaximumAttachmentKeyLength || sha256 is not { Length: 64 } || size <= 0
            || string.IsNullOrEmpty(protectedAttachment))
            throw new ArgumentException("A turn with a spreadsheet names its private copy, what was sent and seals what was prepared.");
        AttachmentKey = attachmentKey; AttachmentSha256 = sha256; AttachmentSize = size; ProtectedAttachment = protectedAttachment;
    }

    public Result Claim(Guid attemptId, DateTime deadlineAtUtc)
    {
        if (State != AiAssistantTurnState.Pending || CancelRequestedAtUtc is not null) return AiAssistantErrors.FenceRejected;
        State = AiAssistantTurnState.Running;
        Stage = "preparing";
        AttemptId = attemptId;
        Fence = checked(Fence + 1);
        DeadlineAtUtc = deadlineAtUtc;
        AdvanceRevision();
        return Result.Success();
    }

    public Result VerifyFence(long fence, DateTime nowUtc)
    {
        if (State != AiAssistantTurnState.Running || Fence != fence) return AiAssistantErrors.FenceRejected;
        if (CancelRequestedAtUtc is not null) return AiAssistantErrors.Canceled;
        if (ContentExpiresAtUtc <= nowUtc || DeadlineAtUtc <= nowUtc) return AiAssistantErrors.Expired;
        return Result.Success();
    }

    public Result BeginProviderStep(long fence, DateTime nowUtc, int maximumSteps)
    {
        var valid = VerifyFence(fence, nowUtc);
        if (valid.IsFailure) return valid;
        if (ProviderSteps >= maximumSteps) return AiAssistantErrors.LimitExceeded;
        ProviderSteps++;
        UsageUnknown = true;
        Stage = "consulting";
        AdvanceRevision();
        return Result.Success();
    }

    public Result RecordProgress(long fence, DateTime nowUtc, string stage, int toolCalls, int toolBytes,
        long? inputTokens, long? outputTokens)
    {
        var valid = VerifyFence(fence, nowUtc);
        if (valid.IsFailure) return valid;
        Stage = stage;
        ToolCalls = checked(ToolCalls + toolCalls);
        ToolBytes = checked(ToolBytes + toolBytes);
        RecordUsage(inputTokens, outputTokens);
        AdvanceRevision();
        return Result.Success();
    }

    public Result Complete(long fence, string protectedAnswer, string protectedEvidences, DateTime nowUtc)
    {
        var valid = VerifyFence(fence, nowUtc);
        if (valid.IsFailure) return valid;
        ProtectedAnswer = protectedAnswer;
        ProtectedEvidences = protectedEvidences;
        SetTerminal(AiAssistantTurnState.Completed, null, nowUtc);
        return Result.Success();
    }

    public Result Fail(long fence, string code, bool uncertain, DateTime nowUtc)
    {
        if (State != AiAssistantTurnState.Running || Fence != fence) return AiAssistantErrors.FenceRejected;
        // I12, review: the end of a copy's drain does not take over a turn its person canceled: it keeps the code of its cut.
        if (CancelRequestedAtUtc is not null && code == AiAssistantErrors.Interrupted.Code)
            code = uncertain ? AiAssistantErrors.ProviderUncertain.Code : AiAssistantErrors.Canceled.Code;
        SetTerminal(CancelRequestedAtUtc is not null ? AiAssistantTurnState.Canceled : uncertain ? AiAssistantTurnState.Uncertain :
            code == AiAssistantErrors.Expired.Code && ProviderSteps == 0 ? AiAssistantTurnState.Expired : AiAssistantTurnState.Failed, code, nowUtc);
        return Result.Success();
    }

    /// <summary>
    /// I12: the copy that stops gives back the turn it took and has not reserved a step for: pending again, for another copy, whose
    /// claim advances the fence, so the one that stopped cannot write over it. One canceled or past its deadline closes as
    /// <see cref="Fail"/> would; one with a step reserved never goes back (the step was counted) and ends with the shutdown code.
    /// </summary>
    public Result Release(long fence, DateTime nowUtc)
    {
        if (State != AiAssistantTurnState.Running || Fence != fence) return AiAssistantErrors.FenceRejected;
        var valid = VerifyFence(fence, nowUtc);
        if (valid.IsFailure) return Fail(fence, valid.Error.Code, false, nowUtc);
        if (ProviderSteps > 0) return Fail(fence, AiAssistantErrors.Interrupted.Code, false, nowUtc);
        State = AiAssistantTurnState.Pending;
        Stage = "pending";
        AttemptId = null;
        DeadlineAtUtc = null;
        AdvanceRevision();
        return Result.Success();
    }

    public void RecordUsage(long? inputTokens, long? outputTokens, decimal? audioSeconds = null,
        long? cachedInputTokens = null, long? cacheWriteTokens = null)
    {
        if (audioSeconds is not null) AudioSeconds = checked((AudioSeconds ?? 0) + audioSeconds.Value);
        if (inputTokens is not null) InputTokens = checked((InputTokens ?? 0) + inputTokens.Value);
        if (outputTokens is not null) OutputTokens = checked((OutputTokens ?? 0) + outputTokens.Value);
        if (cachedInputTokens is not null) CachedInputTokens = checked((CachedInputTokens ?? 0) + cachedInputTokens.Value);
        if (cacheWriteTokens is not null) CacheWriteTokens = checked((CacheWriteTokens ?? 0) + cacheWriteTokens.Value);
        if (inputTokens is not null && outputTokens is not null) ReportedUsageSteps++;
        UsageUnknown = ReportedUsageSteps < ProviderSteps;
    }

    public void RequestCancellation(DateTime nowUtc)
    {
        if (State is not (AiAssistantTurnState.Pending or AiAssistantTurnState.Running)) return;
        CancelRequestedAtUtc ??= nowUtc;
        if (State == AiAssistantTurnState.Pending) SetTerminal(AiAssistantTurnState.Canceled, AiAssistantErrors.Canceled.Code, nowUtc);
        else AdvanceRevision();
    }

    public void Reconcile(DateTime nowUtc, int pendingSeconds, int graceSeconds)
    {
        if (State == AiAssistantTurnState.Pending && SubmittedAtUtc.AddSeconds(pendingSeconds) <= nowUtc)
            SetTerminal(AiAssistantTurnState.Expired, AiAssistantErrors.Expired.Code, nowUtc);
        if (State == AiAssistantTurnState.Running && DeadlineAtUtc?.AddSeconds(graceSeconds) <= nowUtc)
            SetTerminal(CancelRequestedAtUtc is not null ? AiAssistantTurnState.Canceled : ProviderSteps > 0 ? AiAssistantTurnState.Uncertain : AiAssistantTurnState.Expired,
                ProviderSteps > 0 ? AiAssistantErrors.ProviderUncertain.Code : AiAssistantErrors.Expired.Code, nowUtc);
    }

    /// <summary>
    /// RC1-A: the Home retention was shortened after the turn was saved, so its content goes at this cleanup and its expiry comes
    /// forward to it: reads see it expired and its conversation stops waiting for the original date.
    /// </summary>
    public void ExpireContent(DateTime nowUtc)
    {
        if (ContentExpiresAtUtc > nowUtc) ContentExpiresAtUtc = nowUtc;
        PurgeContent();
    }

    public void PurgeContent()
    {
        ProtectedQuestion = null;
        ProtectedTranscript = null;
        ProtectedAttachment = null;
        ProtectedAnswer = null;
        ProtectedEvidences = null;
        AdvanceRevision();
    }

    private void SetTerminal(AiAssistantTurnState state, string? failureCode, DateTime nowUtc)
    {
        State = state;
        Stage = "finished";
        FailureCode = failureCode;
        CompletedAtUtc = nowUtc;
        AdvanceRevision();
    }

    private void AdvanceRevision() => Revision = checked(Revision + 1);
    public override string ToString() => "AiAssistantTurn { content: [REDACTED] }";
}
