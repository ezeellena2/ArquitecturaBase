using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.ArtificialIntelligence;

internal sealed class AiAssistantProposalCoordinatorFixture : IAiAssistantDispatchService, IAiAssistantExecutionService, IAiAssistantReader
{
    private readonly AiAssistantClaimResponse claim;
    private readonly AiAssistantExecutionContextResponse context;
    private readonly Action? stopAfterAdvance;
    private readonly bool normalize;
    private readonly bool read;
    private readonly TimeProvider clock;
    private int monitorReads;
    public int FullTurnReads { get; private set; }
    public AssistantNormalizedAudio? CompletedAudio { get; private set; }
    public StructuredDocumentReading? CompletedReading { get; private set; }
    public LlmConversationUsage? CompletedUsage { get; private set; }
    private bool claimed;
    public AssistantObservedProposal Proposal { get; }
    public AssistantObservedProposal? CompletedProposal { get; private set; }
    public Error? ProviderError { get; set; }
    /// <summary>What the provider answers instead of the fixture's own tools step (AB-433: with its bytes and tokens).</summary>
    public LlmConversationResponse? ProviderAnswer { get; init; }
    public string? FailureCode { get; private set; }
    public bool FailureWasUncertain { get; private set; }
    public int ProviderCalls { get; private set; }
    public int BeginCalls { get; private set; }
    public int CompleteCalls { get; private set; }
    public int RecordCalls { get; private set; }
    public int FailCalls { get; private set; }
    public bool CompletionTokenWasCanceled { get; private set; }
    /// <summary>B3: the cancellation monitor's first read fails, as in a brief database outage, while the provider answers.</summary>
    public bool FailFirstMonitorRead { get; init; }
    /// <summary>I5: preparing the turn throws, as a bug or a failure of the engine itself before anything reaches the provider.</summary>
    public Exception? PrepareFailure { get; init; }
    /// <summary>I12: runs while the turn prepares, before any step, such as the copy's stop.</summary>
    public Action? WhilePreparing { get; init; }
    /// <summary>I12: the provider call, honoring its token like the transport: a cut call is uncertain.</summary>
    public Func<CancellationToken, Task>? DuringProviderCall { get; init; }
    /// <summary>I12, review: runs once the claim landed, such as the copy's stop; a claim cut by its token is only seen as canceled.</summary>
    public Action? WhileClaiming { get; init; }
    /// <summary>I12, review: the advance fails with this code, as a capability whose query failed.</summary>
    public Error? AdvanceError { get; init; }
    /// <summary>I12, review: the release closes the turn (its person canceled it) instead of giving it back.</summary>
    public bool ReleaseClosesTheTurn { get; init; }
    public int ClaimCalls { get; private set; }
    public int ReleaseCalls { get; private set; }
    public Guid TurnId => claim.TurnId;
    public AiAssistantProposalCoordinatorFixture(TimeProvider clock, Action? stopAfterAdvance, bool normalize = false, bool read = false)
    {
        this.normalize = normalize;
        this.read = read;
        this.stopAfterAdvance = stopAfterAdvance;
        this.clock = clock;
        var now = clock.GetUtcNow().UtcDateTime;
        var actor = Guid.NewGuid();
        var conversation = AiConversation.Create(actor, now, "fixture-proposal");
        var turn = AiAssistantTurn.Create(actor, conversation.Id, Guid.NewGuid(), 1, "protected-question", "en", "UTC", AiProvider.OpenAI,
            "fixture-model", 1, now, now.AddDays(30));
        turn.Claim(Guid.NewGuid(), now.AddSeconds(90));
        claim = new(turn.Id, actor, conversation.Id, turn.RequestId, turn.Fence, turn.AttemptId!.Value, turn.DeadlineAtUtc!.Value, "en");
        var row = new AiAssistantTurnRow(turn.Id, actor, conversation.Id, turn.RequestId, 1, turn.State, turn.Stage, turn.Revision, 1, [],
            turn.ProtectedQuestion, null, null, 1, "en", "UTC", AiProvider.OpenAI, "fixture-model", 1, turn.AttemptId, turn.Fence,
            now, now.AddDays(30), turn.DeadlineAtUtc, null, 0, 0, 0, null, null, false, null);
        Proposal = new(turn.Id, Guid.NewGuid(), new("fixture.proposal", 1), new CoordinatorFixturePayload("fictitious"), AssistantCapabilityRole.None);
        context = new(claim, row, new(AiProvider.OpenAI, "fixture-model", "fictitious-key", "fixture policy", [], [], [], null, 1500, 262144, 131072), [], [], 0, 0)
        { Proposals = [Proposal] };
    }
    public Task<Result<AiAssistantClaimResponse?>> ClaimAsync(CancellationToken cancellationToken)
    {
        ClaimCalls++;
        if (claimed) return Task.FromResult(Result.Success<AiAssistantClaimResponse?>(null));
        claimed = true;
        WhileClaiming?.Invoke();
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Result.Success<AiAssistantClaimResponse?>(claim));
    }
    public Task<Result<bool>> BeginProviderStepAsync(AiAssistantClaimResponse accepted, CancellationToken cancellationToken)
    {
        BeginCalls++;
        return Task.FromResult(Result.Success(BeginCalls == 1));
    }
    public Task<Result<AiAssistantExecutionContextResponse>> PrepareAsync(AiAssistantClaimResponse accepted, CancellationToken cancellationToken)
    {
        WhilePreparing?.Invoke();
        return PrepareFailure is { } failure ? throw failure : Task.FromResult(Result.Success(context));
    }
    public async Task<Result<LlmConversationResponse>> CallProviderAsync(AiAssistantExecutionContextResponse accepted, CancellationToken cancellationToken)
    {
        ProviderCalls++;
        if (FailFirstMonitorRead) await AnswerAfterTwoMonitorReadsAsync(cancellationToken);
        if (DuringProviderCall is { } during)
        {
            try { await during(cancellationToken); }
            catch (OperationCanceledException) { return AiAssistantErrors.ProviderUncertain; }
        }
        if (ProviderError is { } error) return Result.Failure<LlmConversationResponse>(error);
        if (ProviderAnswer is { } answer) return answer;
        if (read) return new LlmConversationResponse(LlmDocumentReadingResponse.Read, [], null, new(1200, 300));
        return new LlmConversationResponse(normalize ? "normalizedAudio" : "tools", [], null, normalize ? new(null, null) { AudioSeconds = 2.75m } : new(10, 2));
    }

    // The provider answers once the monitor read twice (the first read failed); a canceled turn aborts the request, as a real
    // provider call does. The fake clock moves the monitor's 500 ms wait; the short real wait lets its continuation run.
    private async Task AnswerAfterTwoMonitorReadsAsync(CancellationToken cancellationToken)
    {
        while (Volatile.Read(ref monitorReads) < 2 && !cancellationToken.IsCancellationRequested)
        {
            ((FakeTimeProvider)clock).Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(TimeSpan.FromMilliseconds(10), CancellationToken.None);
        }
        cancellationToken.ThrowIfCancellationRequested();
    }
    public Task<Result<AiAssistantAdvanceResponse>> AdvanceAsync(AiAssistantExecutionContextResponse accepted, LlmConversationResponse response, CancellationToken cancellationToken)
    {
        stopAfterAdvance?.Invoke();
        if (AdvanceError is { } error) return Task.FromResult(Result.Failure<AiAssistantAdvanceResponse>(error));
        return Task.FromResult(Result.Success(new AiAssistantAdvanceResponse(context, null, [], response.Usage) { Proposal = normalize || read ? null : Proposal,
            NormalizedAudio = normalize ? new("Fictitious visit", ["en"]) : null,
            DocumentReading = read ? new(StructuredDocumentReadability.Readable, null, "es", "| Monto | $ 1.000 |", false) : null }));
    }
    public Task<Result> CompleteAsync(AiAssistantClaimResponse accepted, AiAssistantAdvanceResponse completion, CancellationToken cancellationToken)
    {
        CompleteCalls++;
        CompletionTokenWasCanceled = cancellationToken.IsCancellationRequested;
        CompletedProposal = completion.Proposal;
        CompletedAudio = completion.NormalizedAudio;
        CompletedReading = completion.DocumentReading;
        CompletedUsage = completion.Usage;
        return Task.FromResult(Result.Success());
    }
    public Task<Result> RecordProgressAsync(AiAssistantClaimResponse accepted, AiAssistantAdvanceResponse progress, CancellationToken cancellationToken)
    {
        RecordCalls++;
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Result.Success());
    }
    public Task<Result> FailAsync(AiAssistantClaimResponse accepted, string failureCode, bool uncertain, CancellationToken cancellationToken, LlmConversationUsage? usage = null)
    {
        FailCalls++;
        FailureCode = failureCode;
        FailureWasUncertain = uncertain;
        return Task.FromResult(Result.Success());
    }
    public Task<Result> ExpireAsync(Guid turnId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<Result<bool>> ReleaseAsync(AiAssistantClaimResponse accepted, CancellationToken cancellationToken)
    {
        ReleaseCalls++;
        return Task.FromResult(Result.Success(!ReleaseClosesTheTurn));
    }
    private AiAssistantTurnRow Row => CompleteCalls > 0 ? context.Turn with { State = AiAssistantTurnState.Completed }
        : ReleaseCalls > 0 ? context.Turn with { State = ReleaseClosesTheTurn ? AiAssistantTurnState.Canceled : AiAssistantTurnState.Pending } : context.Turn;
    public Task<AiAssistantTurnRow?> FindTurnAsync(Guid turnId, CancellationToken cancellationToken)
    {
        FullTurnReads++;
        return Task.FromResult<AiAssistantTurnRow?>(Row);
    }
    public Task<AiAssistantCancellationStateRow?> FindCancellationStateAsync(Guid turnId, CancellationToken cancellationToken)
    {
        return FailFirstMonitorRead && Interlocked.Increment(ref monitorReads) == 1
            ? throw new TimeoutException("Fictional brief database outage.")
            : Task.FromResult<AiAssistantCancellationStateRow?>(new(Row.State, Row.Fence, Row.CancelRequestedAtUtc));
    }
    public Task<AiAssistantTurnRow?> FindTurnByRequestAsync(Guid actor, Guid requestId, CancellationToken cancellationToken) => Task.FromResult<AiAssistantTurnRow?>(Row);
    public Task<PagedResult<AiAssistantTurnRow>> ListTurnsAsync(Guid actor, Guid conversationId, ListAiAssistantTurnsRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IReadOnlyList<Guid>> ListRetainedAudioRequestIdsAsync(IReadOnlyCollection<Guid> audioRequestIds, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IReadOnlyList<string>> ListRetainedAttachmentKeysAsync(IReadOnlyCollection<string> attachmentKeys, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IReadOnlyList<Guid>> ListRetainedRequestIdsAsync(string channelId, IReadOnlyCollection<Guid> requestIds, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IReadOnlyDictionary<Guid, string>> ListProtectedAttachmentsAsync(Guid ownerUserId, IReadOnlyCollection<Guid> turnIds, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<AiAssistantWorkloadRow> FindWorkloadAsync(DateTime nowUtc, int leaseGraceSeconds, CancellationToken cancellationToken) =>
        Task.FromResult(new AiAssistantWorkloadRow(0, 0, 0, null, null));
    public Task<int> CountPendingAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<AiConversationRow?> FindConversationAsync(Guid actor, Guid conversationId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<PagedResult<AiConversationRow>> ListConversationsAsync(Guid actor, ListAiConversationsRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
}
internal sealed record CoordinatorFixturePayload(string PrivateText) : AssistantCapabilityPayload;
