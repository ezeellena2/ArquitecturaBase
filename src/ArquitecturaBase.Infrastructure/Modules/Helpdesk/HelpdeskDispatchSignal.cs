using System.Threading.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

/// <summary>A coalescing in-memory notice for the dispatch worker, like WhatsAppInboundSignal; the worker still polls the table.</summary>
internal sealed class HelpdeskDispatchSignal : IHelpdeskDispatchSignal
{
    private readonly Channel<bool> notices = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    public void Notify() => notices.Writer.TryWrite(true);

    /// <summary>Waits for a notice or for <paramref name="timeout"/> on the clock, whichever comes first; only the host's token throws.</summary>
    public async Task WaitAsync(TimeSpan timeout, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        using var timeoutSource = new CancellationTokenSource(timeout, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);
        try
        {
            await notices.Reader.ReadAsync(linked.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The timeout triggers another scan of the table.
        }
    }
}
