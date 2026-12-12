using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

/// <summary>
/// ADR 0046: a voluntary check of the saved connection with fictional data, reserved before the provider is called and closed after it.
/// It records what was observed for one provider, model, destination and revision; it is never a permission. A pending check past its
/// deadline reads uncertain: the call may have been billed, and nothing repeats it.
/// </summary>
public sealed class AiConnectionCheck : Entity
{
    /// <summary>The longest a check waits for its two calls; past it, a pending one is uncertain.</summary>
    public static readonly TimeSpan Deadline = TimeSpan.FromMinutes(2);

    private AiConnectionCheck() { }
    public Guid RequestId { get; private set; }
    public Guid OperatorId { get; private set; }
    public AiProvider Provider { get; private set; }
    public string Model { get; private set; } = string.Empty;
    public string? Endpoint { get; private set; }
    public long ConnectionRevision { get; private set; }
    public AiConnectionCheckState State { get; private set; }
    public AiConnectionCheckStep ConnectionStep { get; private set; }
    public AiConnectionCheckStep ToolCallStep { get; private set; }
    public AiConnectionCheckStep ToolResultStep { get; private set; }
    public string? FailureCode { get; private set; }
    public long? InputTokens { get; private set; }
    public long? OutputTokens { get; private set; }
    public DateTime StartedAtUtc { get; private set; }
    public DateTime? FinishedAtUtc { get; private set; }

    public static AiConnectionCheck Start(Guid requestId, Guid operatorId, AiProvider provider, string model, string? endpoint,
        long connectionRevision, DateTime startedAtUtc)
    {
        if (requestId == Guid.Empty || operatorId == Guid.Empty || !Enum.IsDefined(provider) || !AiModelIdentifier.IsValid(model)
            || connectionRevision < 1 || startedAtUtc.Kind != DateTimeKind.Utc || endpoint is { Length: > AiProviderEndpoint.MaximumLength })
            throw new ArgumentException("A check needs its request, operator, a known provider, a valid model, a saved revision and a UTC start.");
        return new AiConnectionCheck
        {
            RequestId = requestId, OperatorId = operatorId, Provider = provider, Model = model, Endpoint = endpoint,
            ConnectionRevision = connectionRevision, State = AiConnectionCheckState.Pending, StartedAtUtc = startedAtUtc,
        };
    }

    /// <summary>The state as the screen reads it at <paramref name="nowUtc"/>: a pending one past its deadline is uncertain.</summary>
    public AiConnectionCheckState StateAt(DateTime nowUtc) => ReadState(State, StartedAtUtc, nowUtc);

    /// <summary>The same reading for a stored projection.</summary>
    public static AiConnectionCheckState ReadState(AiConnectionCheckState state, DateTime startedAtUtc, DateTime nowUtc) =>
        state == AiConnectionCheckState.Pending && nowUtc > startedAtUtc + Deadline ? AiConnectionCheckState.Uncertain : state;

    /// <summary>
    /// Closes the check with what each step observed. A step runs only after the previous one passed, and the check passed only if all
    /// three did; a failure carries its stable code.
    /// </summary>
    public Result Complete(AiConnectionCheckStep connection, AiConnectionCheckStep toolCall, AiConnectionCheckStep toolResult,
        string? failureCode, long? inputTokens, long? outputTokens, DateTime finishedAtUtc)
    {
        if (State != AiConnectionCheckState.Pending) return AiConnectionCheckErrors.AlreadyFinished;
        var steps = new[] { connection, toolCall, toolResult };
        var passed = steps.TakeWhile(step => step == AiConnectionCheckStep.Passed).Count();
        var consistent = passed == 3 ? failureCode is null
            : steps[passed] == AiConnectionCheckStep.Failed && steps.Skip(passed + 1).All(step => step == AiConnectionCheckStep.NotRun)
                && failureCode is { Length: > 0 and <= 100 };
        if (!consistent || inputTokens < 0 || outputTokens < 0 || finishedAtUtc.Kind != DateTimeKind.Utc) return AiConnectionCheckErrors.Invalid;
        (ConnectionStep, ToolCallStep, ToolResultStep) = (connection, toolCall, toolResult);
        State = passed == 3 ? AiConnectionCheckState.Passed : AiConnectionCheckState.Failed;
        FailureCode = failureCode;
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
        FinishedAtUtc = finishedAtUtc;
        return Result.Success();
    }

    /// <summary>The provider may have answered and billed without us seeing it: recorded once, never repeated.</summary>
    public Result MarkUncertain(string failureCode, DateTime finishedAtUtc)
    {
        if (State != AiConnectionCheckState.Pending) return AiConnectionCheckErrors.AlreadyFinished;
        if (failureCode is not { Length: > 0 and <= 100 } || finishedAtUtc.Kind != DateTimeKind.Utc) return AiConnectionCheckErrors.Invalid;
        State = AiConnectionCheckState.Uncertain;
        FailureCode = failureCode;
        FinishedAtUtc = finishedAtUtc;
        return Result.Success();
    }

    public override string ToString() => $"AiConnectionCheck {{ State = {State} }}";
}

public enum AiConnectionCheckState { Pending, Passed, Failed, Uncertain }

/// <summary>Connection (the provider answered), ToolCall (it called the fictional tool with valid arguments) and ToolResult (it read the
/// tool result and closed with the structured answer).</summary>
public enum AiConnectionCheckStep { NotRun, Passed, Failed }
