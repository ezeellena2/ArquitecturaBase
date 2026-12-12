using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

/// <summary>ADR 0046: check the saved connection at <see cref="ExpectedRevision"/>; the same <see cref="RequestId"/> never calls twice.</summary>
public sealed record CheckAiConnectionRequest(Guid RequestId, long ExpectedRevision);

/// <summary>
/// What a voluntary check observed with fictional data: connection (the provider answered), toolCall (the model called the fictional tool
/// with valid arguments) and toolResult (it read the result and closed with the structured answer). It informs; it is never a permission.
/// </summary>
public sealed record AiConnectionCheckResponse(Guid RequestId, AiProvider Provider, string Model, string? Endpoint, long Revision,
    AiConnectionCheckState State, AiConnectionCheckStep Connection, AiConnectionCheckStep ToolCall, AiConnectionCheckStep ToolResult,
    string? FailureCode, long? InputTokens, long? OutputTokens, DateTime StartedAtUtc, DateTime? FinishedAtUtc)
{
    public static AiConnectionCheckResponse Of(AiConnectionCheck check, DateTime nowUtc) => AiConnectionCheckRow.From(check).ToResponse(nowUtc);
}

/// <summary>A stored check as read, without tracking; its state is read against the clock (a stale pending one is uncertain).</summary>
public sealed record AiConnectionCheckRow(Guid RequestId, AiProvider Provider, string Model, string? Endpoint, long Revision,
    AiConnectionCheckState State, AiConnectionCheckStep Connection, AiConnectionCheckStep ToolCall, AiConnectionCheckStep ToolResult,
    string? FailureCode, long? InputTokens, long? OutputTokens, DateTime StartedAtUtc, DateTime? FinishedAtUtc)
{
    public static AiConnectionCheckRow From(AiConnectionCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return new(check.RequestId, check.Provider, check.Model, check.Endpoint, check.ConnectionRevision, check.State, check.ConnectionStep,
            check.ToolCallStep, check.ToolResultStep, check.FailureCode, check.InputTokens, check.OutputTokens, check.StartedAtUtc, check.FinishedAtUtc);
    }

    public AiConnectionCheckResponse ToResponse(DateTime nowUtc)
    {
        var state = AiConnectionCheck.ReadState(State, StartedAtUtc, nowUtc);
        return new(RequestId, Provider, Model, Endpoint, Revision, state, Connection, ToolCall, ToolResult,
            state == AiConnectionCheckState.Uncertain && FailureCode is null ? AiAssistantErrors.ProviderUncertain.Code : FailureCode,
            InputTokens, OutputTokens, StartedAtUtc, FinishedAtUtc);
    }
}

/// <summary>The reservation of a new check: the saved connection it was taken for, with its protected key, or the stored answer.</summary>
public sealed record AiConnectionCheckReservationResponse(AiConnectionCheckResponse Check, AiConnectionRow? Connection)
{
    public bool IsNew => Connection is not null;
    public override string ToString() => "AiConnectionCheckReservationResponse { credential: [REDACTED] }";
}

/// <summary>What the probe observed, to close the check.</summary>
public sealed record AiConnectionProbeOutcome(AiConnectionCheckStep Connection, AiConnectionCheckStep ToolCall, AiConnectionCheckStep ToolResult,
    string? FailureCode, bool Uncertain, long? InputTokens, long? OutputTokens);
