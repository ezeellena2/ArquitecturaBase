using System.Text.Json.Serialization;

namespace ArquitecturaBase.Application.Models.Assistant;

/// <summary>Whether an optional support request owner is absent, installed with its connection off, or ready to receive requests.</summary>
public enum SupportRequestChannelAvailability
{
    NotInstalled,
    Disabled,
    Available,
}

/// <summary>What a support request reports: a problem with the app or an improvement.</summary>
public enum SupportRequestKind
{
    Problem,
    Improvement,
}

/// <summary>The bounds of a support request for a channel: how many captures, bytes per capture, and title and description lengths.</summary>
public sealed record SupportRequestLimits(
    int MaxCaptures,
    int MaxCaptureBytes,
    int MaxTitleLength,
    int MaxDescriptionLength)
{
    public static SupportRequestLimits None { get; } = new(0, 0, 0, 0);
}

/// <summary>
/// What a channel knows for a named account: whether the owner is installed and enabled, whether that account may request support,
/// which capability proposes a request, and the request limits.
/// </summary>
public sealed record SupportRequestAccess(
    SupportRequestChannelAvailability Availability,
    bool CanRequest,
    AssistantCapabilityReference? ProposeCapability,
    SupportRequestLimits Limits)
{
    public static SupportRequestAccess NotInstalled { get; } =
        new(SupportRequestChannelAvailability.NotInstalled, false, null, SupportRequestLimits.None);

    public bool IsInstalled => Availability != SupportRequestChannelAvailability.NotInstalled;

    public bool IsEnabled => Availability == SupportRequestChannelAvailability.Available;

    public override string ToString() => $"SupportRequestAccess {{ Availability = {Availability}, CanRequest = {CanRequest} }}";
}

/// <summary>A private file copy the channel passes so the support owner copies and validates its bytes as a capture.</summary>
public sealed record SupportRequestCaptureDescriptor(
    string StorageKey,
    string ContentType,
    long Size,
    string Sha256)
{
    public override string ToString() => "SupportRequestCaptureDescriptor { Content = [REDACTED] }";
}

/// <summary>
/// Creates one support request for the explicit person (never the current session): kind, title, description, channel origin,
/// private capture descriptors and the proposal id that guarantees at most one request per proposal.
/// </summary>
public sealed record SupportRequestCreationRequest(
    Guid RequesterUserId,
    SupportRequestKind Kind,
    string Title,
    string Description,
    string ChannelOrigin,
    IReadOnlyList<SupportRequestCaptureDescriptor> Captures,
    Guid ProposalId)
{
    public override string ToString() => "SupportRequestCreationRequest { Content = [REDACTED] }";
}

/// <summary>The support request created from a channel, with its ticket key when the provider already answered during the wait.</summary>
public sealed record SupportRequestCreatedResponse(Guid RequestId, string? TicketKey)
{
    public override string ToString() => $"SupportRequestCreatedResponse {{ RequestId = {RequestId}, TicketKey = {TicketKey} }}";
}

/// <summary>
/// A support request proposed by the assistant in a channel: either complete (<see cref="Kind"/>, single-line <see cref="Title"/> and
/// <see cref="Description"/>, with <see cref="Missing"/> null) or asking for the one missing datum (<c>kind</c> or <c>description</c>).
/// </summary>
public sealed record SupportRequestProposalPayload(
    string? Kind,
    string? Title,
    string? Description,
    string? Missing) : AssistantCapabilityPayload
{
    public const string ProblemKind = "problem";
    public const string ImprovementKind = "improvement";
    public const string MissingKind = "kind";
    public const string MissingDescription = "description";

    [JsonIgnore]
    public bool IsComplete => Missing is null;

    public bool TryGetKind(out SupportRequestKind parsed)
    {
        switch (Kind)
        {
            case ProblemKind:
                parsed = SupportRequestKind.Problem;
                return true;
            case ImprovementKind:
                parsed = SupportRequestKind.Improvement;
                return true;
            default:
                parsed = default;
                return false;
        }
    }
}

/// <summary>Field paths to fix when the model submits an invalid or contradictory support request proposal.</summary>
public sealed record SupportRequestProposalRejectionPayload(IReadOnlyList<string> Paths) : AssistantCapabilityPayload;
