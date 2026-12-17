using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Channels;

internal sealed class AiAssistantOperations(IAiConnectionReader connectionReader, AiAssistantAccessGuard guard,
    AiAssistantSubmissionPolicy submissions, IUnitOfWork unitOfWork, IAiAssistantReader reader,
    AiAssistantResponsePolicy responsePolicy, ILogger<AiAssistantOperations> logger) : IAssistantOperations
{
    public async Task<AssistantAvailabilityResponse> GetAvailabilityAsync(CancellationToken cancellationToken)
    {
        // I17, review: a copy with another key ring offers nothing to the channels, as with a key it cannot read.
        if (!await guard.KeyRingMatchesAsync(cancellationToken)) return new AssistantAvailabilityResponse("notConfigured");
        var connection = await connectionReader.FindAsync(cancellationToken);
        return new AssistantAvailabilityResponse(guard.Availability(connection)) { ReadsDocuments = guard.ReadsDocuments(connection) };
    }

    public Task<Result<AssistantOperationAcceptedResponse>> SubmitAsync(AssistantOperationRequest request, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<AssistantOperationAcceptedResponse>>(logger, "SubmitAssistantOperation", async () =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (submissions.ValidateOperation(request) is { } error) return error;
            return await unitOfWork.ExecuteInTransactionAsync(ct => submissions.AcceptAsync(request, ct), CommitPolicy.OnSuccess, cancellationToken);
        });

    public Task<Result> CancelAsync(AssistantChannelContext context, Guid requestId, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result>(logger, "CancelAssistantOperation", async () =>
        {
            ArgumentNullException.ThrowIfNull(context);
            return await unitOfWork.ExecuteInTransactionAsync(ct => submissions.CancelAsync(context, requestId, ct), CommitPolicy.OnSuccess, cancellationToken);
        });

    public Task<Result<AssistantOperationResponse>> GetAsync(AssistantChannelContext context, Guid requestId, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<AssistantOperationResponse>>(logger, "GetAssistantOperation", async () =>
        {
            ArgumentNullException.ThrowIfNull(context);
            var row = await reader.FindTurnByRequestAsync(context.ActorUserId, requestId, cancellationToken);
            if (row is null || row.ChannelId == "home" || row.ChannelId != context.ChannelId) return AiAssistantErrors.NotFound;
            // I4: a value this version does not know is not «not found»: the version that knows it answers, and the channel waits for it. A
            // finished operation has nothing left for it, so its state and failure go in clear, without the seal (I4, review).
            var captured = guard.ReadSeal(row.ExecutionProfileJson);
            if (AiAssistantAccessGuard.IsUnknown(captured))
                return row.State is AiAssistantTurnState.Pending or AiAssistantTurnState.Running or AiAssistantTurnState.Completed ? captured.Error
                    : new AssistantOperationResponse(requestId, AiAssistantResponsePolicy.State(row.State), null, null, row.FailureCode);
            if (captured.IsFailure || !AiAssistantChannelPolicy.Matches(captured.Value, row.OwnerUserId, row.ChannelId, row.Culture, row.TimeZoneId) ||
                !guard.SameScope(context, captured.Value.ChannelContext)) return AiAssistantErrors.NotFound;
            var access = await guard.AuthorizeCapturedAsync(captured.Value.ChannelContext, cancellationToken);
            if (access.IsFailure) return access.Error;
            if (!await guard.CanReadAsync(context.ActorUserId, row.RequiredPermissions, cancellationToken)) return AiAssistantErrors.ContentBlocked;
            if (captured.Value.OccurredAtUtc is not { Kind: DateTimeKind.Utc } occurredAtUtc) return AiAssistantErrors.ContentUnavailable;
            var mapped = responsePolicy.Map(row, true, 0);
            if (mapped.IsFailure) return mapped.Error;
            // A reading's question is the descriptor of its document, in any state while its content lasts.
            var document = mapped.Value.ReadDocument ?? (captured.Value.Purpose == AiAssistantPurpose.ReadDocument
                ? AiAssistantDocumentPolicy.ReadDescriptor(mapped.Value.Question) : null);
            var provenance = new AssistantOperationProvenance(captured.Value.ModelProfileId, captured.Value.ModelProfileVersion,
                captured.Value.InstructionsId, captured.Value.InstructionsVersion, occurredAtUtc, captured.Value.ChannelContext.ChannelId);
            // A normalization's question is the descriptor of its recording, likewise (I13).
            var audio = mapped.Value.NormalizedRecording ?? (captured.Value.Purpose == AiAssistantPurpose.NormalizeAudio
                ? AiAssistantAudioPolicy.ReadDescriptor(mapped.Value.Question) : null);
            AssistantPersonalAnswer? personalAnswer = null;
            var personal = AssistantReadProposal.Reference;
            if (mapped.Value.ObservedProposal?.Capability == personal &&
                mapped.Value.Answer is { Kind: "proposal", EvidenceIds.Count: > 0 } answer)
            {
                var cited = mapped.Value.Evidences.Where(e => e.SourceId == personal.Id && e.SourceVersion == personal.Version &&
                    answer.EvidenceIds.Contains(e.Id)).ToArray();
                if (cited.Length != answer.EvidenceIds.Count) return AiAssistantErrors.InvalidOutput;
                personalAnswer = new(answer.Text, [.. cited.SelectMany(e => e.Rows).SelectMany(r => r.Values).Select(v => v.Value)]);
            }
            return new AssistantOperationResponse(requestId, mapped.Value.State, mapped.Value.ObservedProposal, provenance, row.FailureCode)
                { TurnTimeoutSeconds = submissions.TurnTimeoutSeconds, NormalizedAudio = mapped.Value.NormalizedAudio, Audio = audio, DocumentReading = mapped.Value.DocumentReading, Document = document,
                    PersonalAnswer = personalAnswer, Proposals = mapped.Value.ObservedProposals };
        });

}
