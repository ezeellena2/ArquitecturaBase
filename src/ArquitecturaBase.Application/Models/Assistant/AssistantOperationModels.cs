using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Application.Models.Assistant;

public sealed record AssistantAvailabilityResponse(string State)
{
    /// <summary>
    /// Whether the installation reads a PDF or a photo (ReadDocument): what Home publishes as <c>documentReading</c>, without the
    /// person's part. Only for the channels: never serialized, so the bodies that carry the availability do not change.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ReadsDocuments { get; init; }
}

public sealed record AssistantOperationRequest(Guid RequestId, AssistantChannelContext Context,
    string Text, DateTime OccurredAtUtc, DateTime ContentExpiresAtUtc)
{
    public AssistantAudioInput? Audio { get; init; }
    /// <summary>A document to read (ReadDocument), alone: never with text, an audio, an attachment, a previous operation or tools.</summary>
    public AssistantDocumentInput? Document { get; init; }
    /// <summary>A file, a spreadsheet or a read document, that goes with an interpretation, never with an audio; it becomes the conversation's.</summary>
    public AssistantAttachmentInput? Attachment { get; init; }
    /// <summary>The operation this message continues, the latest of its channel conversation: the turn joins that engine conversation.</summary>
    public Guid? PreviousRequestId { get; init; }
    public override string ToString() => "AssistantOperationRequest { Content = [REDACTED] }";
}

public sealed record AssistantOperationAcceptedResponse(Guid RequestId, string State, int? TurnTimeoutSeconds = null);

public sealed record AssistantOperationProvenance(string ModelProfileId, int ModelProfileVersion,
    string InstructionsId, int InstructionsVersion, DateTime OccurredAtUtc, string ChannelId);

/// <summary>IsCurrent is false once a later turn of the same conversation closed on a proposal of the same capability or of its group.</summary>
public sealed record AssistantProposalLookupResponse(AssistantChannelContext Context, AssistantObservedProposal Proposal,
    AssistantOperationProvenance Provenance, bool IsCurrent)
{
    /// <summary>The file of the proposal's turn, a spreadsheet or a document, its own or inherited; null in a turn without one.</summary>
    public AssistantAttachmentDescriptor? Attachment { get; init; }
    public override string ToString() => "AssistantProposalLookupResponse { Content = [REDACTED] }";
}

/// <summary>The provider's verbatim answer for the authorized recipient.</summary>
public sealed record AssistantPersonalAnswer(string Text)
{
    public override string ToString() => "AssistantPersonalAnswer { Content = [REDACTED] }";
}

/// <summary>The stable failure codes of an operation that a channel may act on, without naming the module that answers it.</summary>
public static class AssistantOperationFailures
{
    /// <summary>The turn went over its limits (its bytes, steps or time): the same question fails the same way.</summary>
    public const string LimitExceeded = "Ai.Assistant.LimitExceeded";
}

public sealed record AssistantOperationResponse(Guid RequestId, string State, AssistantObservedProposal? Proposal,
    AssistantOperationProvenance? Provenance, string? FailureCode)
{
    public AssistantPersonalAnswer? PersonalAnswer { get; init; }
    public int? TurnTimeoutSeconds { get; init; }
    /// <summary>Every proposal the operation closed on, in order (assistant_proposal@2 selects up to three); the first is <see cref="Proposal"/>.</summary>
    public IReadOnlyList<AssistantObservedProposal> Proposals { get; init; } = [];
    public AssistantNormalizedAudio? NormalizedAudio { get; init; }
    /// <summary>The recording a NormalizeAudio hears (the descriptor of its copy), in any state while its content lasts.</summary>
    public AssistantAudioInput? Audio { get; init; }
    /// <summary>What a completed ReadDocument read, while its content lasts.</summary>
    public StructuredDocumentReading? DocumentReading { get; init; }
    /// <summary>The document a ReadDocument reads (the descriptor of its copy), in any state while its content lasts.</summary>
    public AssistantDocumentInput? Document { get; init; }
    public override string ToString() => "AssistantOperationResponse { Content = [REDACTED] }";
}
