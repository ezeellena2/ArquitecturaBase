using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

public sealed record AiConversationRow(Guid Id, Guid OwnerUserId, AiConversationState State, long Revision,
    DateTime LastActivityAtUtc, string[] RequiredPermissions, Guid? ActiveRequestId, AiConversationQuestionRow? FirstQuestion = null)
{
    public override string ToString() => "AiConversationRow { content: [REDACTED] }";
}
public sealed record AiConversationQuestionRow(Guid TurnId, long PayloadRevision, string? ProtectedQuestion, DateTime ContentExpiresAtUtc)
{
    public string? ProtectedTranscript { get; init; }
    public string? AttachmentKey { get; init; }
    /// <summary>Only for a first turn without text, to name the conversation after its spreadsheet: the page never brings it.</summary>
    public string? ProtectedAttachment { get; init; }
    public override string ToString() => "AiConversationQuestionRow { content: [REDACTED] }";
}
public sealed record AiAssistantTurnRow(Guid Id, Guid OwnerUserId, Guid ConversationId, Guid RequestId, int Ordinal,
    AiAssistantTurnState State, string Stage, long Revision, long ConversationRevision, string[] RequiredPermissions,
    string? ProtectedQuestion, string? ProtectedAnswer, string? ProtectedEvidences, long PayloadRevision,
    string Culture, string TimeZoneId, AiProvider Provider, string Model, long ConnectionRevision,
    Guid? AttemptId, long Fence, DateTime SubmittedAtUtc, DateTime ContentExpiresAtUtc, DateTime? DeadlineAtUtc,
    DateTime? CancelRequestedAtUtc, int ProviderSteps, int ToolCalls, int ToolBytes,
    long? InputTokens, long? OutputTokens, bool UsageUnknown, string? FailureCode)
{
    public decimal? AudioSeconds { get; init; }
    public Guid? AudioRequestId { get; init; }
    public string? ProtectedTranscript { get; init; }
    public string? AttachmentKey { get; init; }
    public string? AttachmentSha256 { get; init; }
    public long? AttachmentSize { get; init; }
    /// <summary>Never projected: who shows or names a turn's spreadsheet asks for it (AiAssistantAttachmentPolicy).</summary>
    public string? ProtectedAttachment { get; init; }
    public string ChannelId { get; init; } = "home";
    public string? ExecutionProfileJson { get; init; }
    public IReadOnlyList<AiAssistantToolResultRow> ToolResults { get; init; } = [];
    public override string ToString() => "AiAssistantTurnRow { content: [REDACTED] }";
}
public sealed record AiAssistantCancellationStateRow(AiAssistantTurnState State, long Fence, DateTime? CancelRequestedAtUtc);

/// <summary>The spreadsheet a turn has, own or inherited, for the next turn of its conversation to inherit it.</summary>
public sealed record AiAssistantAttachmentRow(Guid TurnId, long PayloadRevision, DateTime ContentExpiresAtUtc, string AttachmentKey, string? ProtectedAttachment)
{
    public override string ToString() => "AiAssistantAttachmentRow { content: [REDACTED] }";
}
/// <summary>What a turn named before it was accepted, for removing its conversation (I2): its recording and the key of the copy it holds,
/// which names a Home reading's request.</summary>
public sealed record AiAssistantNamedSourceRow(Guid? AudioRequestId, string? AttachmentKey);

public sealed record AiAssistantNamedReceiptRow(Guid RequestId, Guid ConversationId, Guid TurnId);
/// <summary>How the purge tells a Home recording or reading no turn named (I2): a turn names a recording by its request and holds the copy
/// of a reading, whose key is the prefix, the reading's request and one of the extensions, so it is compared whole.</summary>
public sealed record AiAssistantUnnamedSources(DateTime SubmittedBeforeUtc, string AudioChannelId, string DocumentChannelId, string DocumentKeyPrefix,
    IReadOnlyList<string> DocumentKeyExtensions);
/// <summary>RC1-A: how the purge finds Home content older than the administrator's days, saved before they were shortened: the channels of
/// the Home assistant (its conversations, recordings and readings) and the cut on the submission instant.</summary>
public sealed record AiAssistantHomeRetention(DateTime SubmittedBeforeUtc, IReadOnlyList<string> ChannelIds);
public sealed record AiAssistantBudgetCounts(int ActorAccepted, int InstallationAccepted, int Pending, int Running);
public sealed record AiAssistantWorkloadRow(int Pending, int Running, int ExpiredRunning,
    DateTime? OldestPendingAtUtc, DateTime? OldestOverdueContentAtUtc, int AcceptedToday = 0);

public sealed record AiAssistantToolResultRow(int Ordinal, string ToolId, int Version, string? ProtectedResult)
{
    public override string ToString() => "AiAssistantToolResultRow { content: [REDACTED] }";
}
