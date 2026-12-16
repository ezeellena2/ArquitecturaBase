using System.Runtime.CompilerServices;
using ArquitecturaBase.Application.Interfaces.Integrations.Notifications;
using ArquitecturaBase.Application.Models.Notifications;

namespace AssistantQualification;

// Subscribe before the first GET. A completion during that read remains in the stream.
// A single final GET at the deadline covers a lost notice without submitting another request.
internal sealed class QualificationUpdates(ILiveNoticeHub hub, TimeProvider clock)
{
    public async IAsyncEnumerable<Guid> ObserveAsync(Guid actor, Guid requestId, [EnumeratorCancellation] CancellationToken ct)
    {
        var opened = hub.TryOpen(actor, new HashSet<string>(), null);
        if (opened.IsFailure) throw new InvalidOperationException("Cannot subscribe to qualification updates.");
        await using var stream = opened.Value;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(240), clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        await using var frames = stream.Frames.GetAsyncEnumerator(linked.Token);
        yield return requestId;
        while (true)
        {
            try
            {
                if (!await frames.MoveNextAsync()) break;
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested && !ct.IsCancellationRequested) { break; }
            if (Matches(frames.Current, requestId)) yield return requestId;
        }
        ct.ThrowIfCancellationRequested();
        yield return requestId;
    }

    internal static bool Matches(LiveNoticeFrame frame, Guid id) =>
        frame.Kind == LiveNoticeFrameKind.Resync ||
        frame.Notice is { Type: "ai.turn" } notice && (notice.Id is null || notice.Id == id);
}
