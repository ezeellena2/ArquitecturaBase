using ArquitecturaBase.Application.Common.Logging;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiAssistantDispatchService : IAiAssistantDispatchService
{
    private readonly IAiAssistantRepository repository;
    private readonly IUnitOfWork unitOfWork;
    private readonly AiAssistantDispatchGuard dispatchGuard;
    private readonly IAiConversationProtector protector;
    private readonly AiAssistantLimits limits;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<AiAssistantDispatchService> logger;
    private readonly IReadOnlyList<IAssistantOperationCompletionSignal> completionSignals;

    public AiAssistantDispatchService(IAiAssistantRepository repository, IUnitOfWork unitOfWork, AiAssistantDispatchGuard dispatchGuard,
        IAiConversationProtector protector, AiAssistantLimits limits, TimeProvider timeProvider, ILogger<AiAssistantDispatchService> logger,
        IEnumerable<IAssistantOperationCompletionSignal> completionSignals)
    {
        this.repository = repository;
        this.unitOfWork = unitOfWork;
        this.dispatchGuard = dispatchGuard;
        this.protector = protector;
        this.limits = limits;
        this.timeProvider = timeProvider;
        this.logger = logger;
        this.completionSignals = [.. completionSignals];
    }

    internal AiAssistantDispatchService(IAiAssistantRepository repository, IUnitOfWork unitOfWork, AiAssistantDispatchGuard dispatchGuard,
        IAiConversationProtector protector, AiAssistantLimits limits, TimeProvider timeProvider, ILogger<AiAssistantDispatchService> logger,
        IAssistantOperationCompletionSignal completionSignal)
        : this(repository, unitOfWork, dispatchGuard, protector, limits, timeProvider, logger, [completionSignal])
    {
    }
    // A poll (I10): each lane asks every second, so it does not go through OperationLog; the coordinator logs a failure in Warning.
    public async Task<Result<AiAssistantClaimResponse?>> ClaimAsync(CancellationToken cancellationToken)
    {
        AiAssistantTurn? terminalTurn = null;
        var outcome = await ExecuteClosingAsync<Result<AiAssistantClaimResponse?>>(async ct =>
        {
            await dispatchGuard.LockInstallationAsync(ct);
            // I4: what this version does not understand stays pending for the version that does, and the next one is taken: the pending ones
            // in order, in one query (at most the pending capacity, plus one), chosen in memory (I4, review).
            var pending = await repository.ListPendingAsync(limits.PendingCapacity + 1, ct);
            var turn = pending.FirstOrDefault(dispatchGuard.Understands);
            terminalTurn = turn;
            if (turn is null) return Result.Success<AiAssistantClaimResponse?>(null);
            await repository.LockActorAsync(turn.OwnerUserId, ct);
            await repository.LockConversationAsync(turn.ConversationId, ct);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            turn.Reconcile(now, limits.PendingSeconds, limits.LeaseGraceSeconds);
            if (turn.State != AiAssistantTurnState.Pending) return Result.Success<AiAssistantClaimResponse?>(null);
            // I19: only what is running, the one number the claim uses; the day's quota is the acceptance's.
            if (await repository.CountRunningAsync(ct) >= limits.RunningCapacity) return Result.Success<AiAssistantClaimResponse?>(null);
            var claimed = turn.Claim(Guid.NewGuid(), now.AddSeconds(limits.RunningSeconds));
            if (claimed.IsFailure) return claimed.Error;
            // ADR 0039: the close at its time, if the copy that runs it never closes it.
            repository.AddExpiry(turn);
            var access = await dispatchGuard.ValidateAsync(turn, ct);
            if (access is not null)
            {
                turn.Fail(turn.Fence, access.Code, false, now);
                return Result.Success<AiAssistantClaimResponse?>(null);
            }
            return Result.Success<AiAssistantClaimResponse?>(new(turn.Id, turn.OwnerUserId, turn.ConversationId, turn.RequestId,
                turn.Fence, turn.AttemptId!.Value, turn.DeadlineAtUtc!.Value, turn.Culture) { TraceParent = turn.TraceParent });
        }, () => terminalTurn, cancellationToken);
        return outcome;
    }

    public Task<Result<bool>> BeginProviderStepAsync(AiAssistantClaimResponse claim, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<bool>>(logger, "BeginProviderStepAsync", async () =>
        {
            AiAssistantTurn? terminalTurn = null;
            var outcome = await ExecuteClosingAsync(async ct =>
            {
                await dispatchGuard.LockAsync(claim, ct);
                var turn = await repository.GetTurnAsync(claim.TurnId, ct);
                terminalTurn = turn;
                if (turn is null) return Result.Success(false);
                var now = timeProvider.GetUtcNow().UtcDateTime;
                var valid = turn.VerifyFence(claim.Fence, now);
                var access = valid.IsFailure ? valid.Error : await dispatchGuard.ValidateAsync(turn, ct);
                if (access is not null)
                {
                    if (turn.State == AiAssistantTurnState.Running && turn.Fence == claim.Fence) turn.Fail(claim.Fence, access.Code, false, now);
                    return Result.Success(false);
                }
                // Personal reads have a variable discovery path. The original deadline, cancellation,
                // context size, aggregate tool budget and per-step authorization still apply.
                var begun = turn.BeginProviderStep(claim.Fence, now, claim.ContinuingPersonalRead ? int.MaxValue : limits.ProviderSteps);
                if (begun.IsFailure)
                {
                    turn.Fail(claim.Fence, begun.Error.Code, false, now);
                    return Result.Success(false);
                }
                await dispatchGuard.ReserveSourcesAsync(turn, ct);
                return Result.Success(true);
            }, () => terminalTurn, cancellationToken);
            return outcome;
        });

    public Task<Result> RecordProgressAsync(AiAssistantClaimResponse claim, AiAssistantAdvanceResponse progress, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result>(logger, "RecordProgressAsync", async () =>
        {
            AiAssistantTurn? terminalTurn = null;
            var outcome = await ExecuteClosingAsync(async ct =>
            {
                await dispatchGuard.LockAsync(claim, ct);
                var turn = await repository.GetTurnAsync(claim.TurnId, ct);
                terminalTurn = turn;
                if (turn is null) return Result.Failure(AiAssistantErrors.FenceRejected);
                var now = timeProvider.GetUtcNow().UtcDateTime;
                var valid = turn.VerifyFence(claim.Fence, now);
                if (valid.IsFailure) return valid;
                var recorded = await RecordToolsAsync(turn, progress, ct);
                if (!recorded) return Result.Success();
                turn.RecordUsage(progress.Usage?.InputTokens, progress.Usage?.OutputTokens, progress.Usage?.AudioSeconds,
                    progress.Usage?.CachedInputTokens, progress.Usage?.CacheWriteTokens);
                var access = await dispatchGuard.ValidateAsync(turn, ct);
                if (access is not null) return turn.Fail(claim.Fence, access.Code, false, now);
                return turn.RecordProgress(claim.Fence, now, "composing", progress.Context.ToolCalls - turn.ToolCalls,
                    progress.Context.ToolBytes - turn.ToolBytes, null, null);
            }, () => terminalTurn, cancellationToken);
            return outcome;
        });

    public Task<Result> CompleteAsync(AiAssistantClaimResponse claim, AiAssistantAdvanceResponse completion, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result>(logger, "CompleteAsync", async () =>
        {
            AiAssistantTurn? terminalTurn = null;
            var outcome = await ExecuteClosingAsync(async ct =>
            {
                await dispatchGuard.LockAsync(claim, ct);
                var turn = await repository.GetTurnAsync(claim.TurnId, ct);
                terminalTurn = turn;
                if (turn is null) return Result.Failure(AiAssistantErrors.FenceRejected);
                if (turn.State == AiAssistantTurnState.Completed && turn.Fence == claim.Fence) return Result.Success();
                var now = timeProvider.GetUtcNow().UtcDateTime;
                if (turn.State != AiAssistantTurnState.Running || turn.Fence != claim.Fence) return Result.Failure(AiAssistantErrors.FenceRejected);
                turn.RecordUsage(completion.Usage?.InputTokens, completion.Usage?.OutputTokens, completion.Usage?.AudioSeconds,
                    completion.Usage?.CachedInputTokens, completion.Usage?.CacheWriteTokens);
                var valid = turn.VerifyFence(claim.Fence, now);
                var access = valid.IsFailure ? valid.Error : await dispatchGuard.ValidateAsync(turn, ct, completion.Context);
                if (access is not null) return turn.Fail(claim.Fence, access.Code, false, now);
                var execution = AiAssistantChannelPolicy.Read(turn.ExecutionProfileJson);
                var purpose = execution.IsSuccess ? execution.Value.Purpose : AiAssistantPurpose.Interpret;
                var evidence = VerifySources(completion, turn.Id, purpose, limits);
                if (evidence.IsFailure) return turn.Fail(claim.Fence, evidence.Error.Code, false, now);
                await RecordToolsAsync(turn, completion, ct);
                turn.RecordProgress(claim.Fence, now, "verifying", completion.Context.ToolCalls - turn.ToolCalls,
                    completion.Context.ToolBytes - turn.ToolBytes, null, null);
                var answerJson = AnswerJson(completion, turn.Id);
                if (answerJson.IsFailure) return turn.Fail(claim.Fence, answerJson.Error.Code, false, now);
                var evidenceJson = JsonSerializer.Serialize(completion.Context.Evidences, AiAssistantResponsePolicy.JsonOptions);
                var answer = protector.Protect(turn.OwnerUserId, turn.ConversationId, turn.Id, "answer", turn.PayloadRevision, answerJson.Value);
                var evidences = protector.Protect(turn.OwnerUserId, turn.ConversationId, turn.Id, "evidences", turn.PayloadRevision, evidenceJson);
                var result = turn.Complete(claim.Fence, answer, evidences, now);
                if (result.IsSuccess)
                {
                    var conversation = await repository.GetConversationAsync(turn.OwnerUserId, turn.ConversationId, ct);
                    conversation!.Touch(now);
                }
                return result;
            }, () => terminalTurn, cancellationToken);
            return outcome;
        });

    // Whether what came back is what the purpose of the turn closes with, and the answer names only what was read.
    private static Result VerifySources(AiAssistantAdvanceResponse completion, Guid turnId, AiAssistantPurpose purpose, AiAssistantLimits limits)
    {
        // A technical result closes alone: no answer, proposal or tool, and only the one of its own purpose.
        var technicalOnly = completion.Answer is null && completion.Proposal is null && completion.NewTools.Count == 0 && completion.Context.ToolCalls == 0 &&
            completion.Context.ObservedTools.Count == 0 && completion.Context.ToolBytes == 0;
        return purpose switch
        {
            AiAssistantPurpose.NormalizeAudio => completion.NormalizedAudio is { } normalized && AiAssistantAudioPolicy.Valid(normalized, limits.QuestionCharacters) &&
                completion.DocumentReading is null && technicalOnly ? Result.Success() : Result.Failure(AiAssistantErrors.InvalidOutput),
            AiAssistantPurpose.ReadDocument => completion.DocumentReading is { } read && AiAssistantDocumentPolicy.Valid(read, limits.MaximumReadingCharacters) &&
                completion.NormalizedAudio is null && technicalOnly ? Result.Success() : Result.Failure(AiAssistantErrors.InvalidOutput),
            _ => completion.NormalizedAudio is not null || completion.DocumentReading is not null ? Result.Failure(AiAssistantErrors.InvalidOutput)
                : completion.Proposal is not null && completion.Proposal.TurnId != turnId ? Result.Failure(AiAssistantErrors.InvalidOutput)
                : completion.Answer is not null ? AiAssistantEvidenceVerifier.Verify(completion.Answer, completion.Context.Evidences, completion.Proposal is not null)
                : completion.Proposal is not null ? Result.Success() : Result.Failure(AiAssistantErrors.InvalidOutput),
        };
    }

    // The answer as it is stored.
    private static Result<string> AnswerJson(AiAssistantAdvanceResponse completion, Guid turnId)
    {
        string answerJson;
        if (completion.NormalizedAudio is { } audio)
            answerJson = JsonSerializer.Serialize(new { kind = "normalizedAudio", audio.Text, audio.Languages }, AiAssistantResponsePolicy.JsonOptions);
        else if (completion.DocumentReading is { } reading)
            answerJson = AiAssistantDocumentPolicy.SerializeReading(reading);
        else if (completion.Proposal is { } proposal)
        {
            // assistant_proposal@2 may select several, kept in their order; a single one is stored as it always was.
            IReadOnlyList<AssistantObservedProposal> chosen = completion.Proposals.Count == 0 ? [proposal] : completion.Proposals;
            if (chosen[0].Id != proposal.Id) return AiAssistantErrors.InvalidOutput;
            var ordinals = new List<int>();
            foreach (var item in chosen)
            {
                var selected = completion.Context.ObservedTools.SingleOrDefault(t => t.ProposalId == item.Id &&
                    t.ToolId == item.Capability.Id && t.Version == item.Capability.Version && t.Kind == AssistantCapabilityKind.Proposal);
                if (selected is null || item.TurnId != turnId) return AiAssistantErrors.InvalidOutput;
                ordinals.Add(selected.Ordinal);
            }
            answerJson = ordinals.Count > 1
                ? JsonSerializer.Serialize(new { kind = "proposals", ordinals }, AiAssistantResponsePolicy.JsonOptions)
                : completion.Answer is { } explanation
                    ? JsonSerializer.Serialize(new { kind = "proposal", ordinal = ordinals[0], explanation.Text, explanation.EvidenceIds }, AiAssistantResponsePolicy.JsonOptions)
                    : JsonSerializer.Serialize(new { kind = "proposal", ordinal = ordinals[0] }, AiAssistantResponsePolicy.JsonOptions);
        }
        else answerJson = AiAssistantResponsePolicy.EncodeAnswer(completion.Answer!, completion.Context.InheritedPrivateContext);
        return answerJson;
    }

    public Task<Result> FailAsync(AiAssistantClaimResponse claim, string failureCode, bool uncertain, CancellationToken cancellationToken, LlmConversationUsage? usage = null) =>
        OperationLog.RunAsync<Result>(logger, "FailAsync", async () =>
        {
            AiAssistantTurn? terminalTurn = null;
            var outcome = await ExecuteClosingAsync(async ct =>
            {
                await dispatchGuard.LockAsync(claim, ct);
                var turn = await repository.GetTurnAsync(claim.TurnId, ct);
                terminalTurn = turn;
                if (turn is null) return Result.Failure(AiAssistantErrors.FenceRejected);
                if (turn.State is not (AiAssistantTurnState.Pending or AiAssistantTurnState.Running)) return Result.Success();
                turn.RecordUsage(usage?.InputTokens, usage?.OutputTokens, usage?.AudioSeconds,
                    usage?.CachedInputTokens, usage?.CacheWriteTokens);
                return turn.Fail(claim.Fence, failureCode, uncertain, timeProvider.GetUtcNow().UtcDateTime);
            }, () => terminalTurn, cancellationToken);
            return outcome;
        });

    // I12: back to pending under the same locks and fence; one that cannot go back (canceled, past its deadline or with a step) closes,
    // and only then is the channel woken.
    public Task<Result<bool>> ReleaseAsync(AiAssistantClaimResponse claim, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<bool>>(logger, "ReleaseAsync", async () =>
        {
            AiAssistantTurn? terminalTurn = null;
            var outcome = await ExecuteClosingAsync(async ct =>
            {
                await dispatchGuard.LockAsync(claim, ct);
                var turn = await repository.GetTurnAsync(claim.TurnId, ct);
                terminalTurn = turn;
                if (turn is null) return Result.Failure(AiAssistantErrors.FenceRejected);
                return turn.Release(claim.Fence, timeProvider.GetUtcNow().UtcDateTime);
            }, () => terminalTurn, cancellationToken);
            if (outcome.IsFailure) return outcome.Error;
            return terminalTurn!.State == AiAssistantTurnState.Pending;
        });

    // ADR 0039: the close of a turn at its time, under the same locks as the batch reconciliation. Only a turn that this close ends is
    // announced: one not due yet, already closed or unknown stays as it is, without another notice.
    public Task<Result> ExpireAsync(Guid turnId, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result>(logger, "ExpireAsync", async () =>
        {
            AiAssistantTurn? terminalTurn = null;
            return await ExecuteClosingAsync(async ct =>
            {
                await repository.LockBudgetAsync(ct);
                var turn = await repository.GetTurnAsync(turnId, ct);
                if (turn is null) return Result.Success();
                await repository.LockActorAsync(turn.OwnerUserId, ct);
                await repository.LockConversationAsync(turn.ConversationId, ct);
                var state = turn.State;
                turn.Reconcile(timeProvider.GetUtcNow().UtcDateTime, limits.PendingSeconds, limits.LeaseGraceSeconds);
                if (turn.State != state) terminalTurn = turn;
                return Result.Success();
            }, () => terminalTurn, cancellationToken);
        });

    // ADR 0039: the owner of the channel hears of a terminal close in the same unit of work, through the outbox, so its notice leaves
    // with the commit; a failed Result does not commit and a rollback discards it. Reiterating a known close only repeats the notice.
    private Task<TResult> ExecuteClosingAsync<TResult>(Func<CancellationToken, Task<TResult>> work, Func<AiAssistantTurn?> touched,
        CancellationToken cancellationToken) where TResult : Result =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var result = await work(ct);
            if (result.IsSuccess && touched() is { State: AiAssistantTurnState.Completed or AiAssistantTurnState.Failed
                or AiAssistantTurnState.Uncertain or AiAssistantTurnState.Canceled or AiAssistantTurnState.Expired } turn)
            {
                foreach (var completionSignal in completionSignals)
                {
                    await completionSignal.NotifyAsync(turn.ChannelId, turn.RequestId, turn.ChannelConversationId, ct);
                }
            }
            return result;
        }, CommitPolicy.OnSuccess, cancellationToken);

    private async Task<bool> RecordToolsAsync(AiAssistantTurn turn, AiAssistantAdvanceResponse progress, CancellationToken ct)
    {
        if (progress.NewTools.Count == 0) return true;
        var previous = await repository.ListToolsAsync(turn.Id, ct);
        var fresh = progress.NewTools.Where(t => !previous.Any(p => p.ToolCallId == t.CallId)).ToArray();
        if (fresh.Length == 0) return false;
        var conversation = await repository.GetConversationAsync(turn.OwnerUserId, turn.ConversationId, ct);
        foreach (var tool in fresh)
        {
            conversation?.RequirePermissions(tool.RequiredPermissions);
            var stored = tool.Kind == AssistantCapabilityKind.Proposal
                ? JsonSerializer.Serialize(new { output = JsonSerializer.Deserialize<JsonElement>(tool.ResultJson), tool.ReadOrdinals }, AiAssistantResponsePolicy.JsonOptions)
                : tool.ResultJson;
            var protectedResult = protector.Protect(turn.OwnerUserId, turn.ConversationId, turn.Id, "tool:" + tool.Ordinal,
                turn.PayloadRevision, stored);
            repository.AddTool(AiAssistantToolExecution.Create(turn.Id, tool.Ordinal, tool.CallId, tool.ToolId, tool.Version,
                tool.RequiredPermissions.ToArray(), tool.Evidence?.Id.ToString("D") ?? string.Empty,
                tool.Evidence?.ObservedAtUtc ?? tool.ObservedAtUtc, protectedResult, tool.Bytes, tool.State));
        }
        return true;
    }
}
