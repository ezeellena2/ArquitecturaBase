using System.Collections.Concurrent;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Assistant;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;

/// <summary>The Home proposals a test hands out, by owner, request and id; anything else is unavailable, as an expired turn.</summary>
internal sealed class ScriptedAssistantProposalLookup : IAssistantProposalLookup
{
    private readonly ConcurrentDictionary<(Guid Owner, Guid Request, Guid Proposal), AssistantProposalLookupResponse> proposals = new();
    private int reads;
    private ReadHold? hold;

    public int Reads => Volatile.Read(ref reads);

    public void Add(Guid ownerUserId, Guid requestId, AssistantProposalLookupResponse response) =>
        proposals[(ownerUserId, requestId, response.Proposal.Id)] = response;

    /// <summary>The next read waits until the test releases it: a tap that already saw nothing created stays there while another goes on.</summary>
    public ReadHold HoldNextRead()
    {
        var next = new ReadHold();
        Volatile.Write(ref hold, next);
        return next;
    }

    public async Task<Result<AssistantProposalLookupResponse>> FindAsync(Guid actorUserId, Guid requestId, Guid proposalId,
        IReadOnlyCollection<string> capabilityGroup, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref reads);
        if (Interlocked.Exchange(ref hold, null) is { } held) await held.WaitAsync(cancellationToken);
        return proposals.TryGetValue((actorUserId, requestId, proposalId), out var response) ? response : AssistantOperationErrors.Unavailable;
    }

    public sealed class ReadHold
    {
        private readonly TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Completes once the held read started.</summary>
        public Task Reached => reached.Task;

        public void Release() => released.TrySetResult();

        internal Task WaitAsync(CancellationToken cancellationToken)
        {
            reached.TrySetResult();
            return released.Task.WaitAsync(cancellationToken);
        }
    }
}
