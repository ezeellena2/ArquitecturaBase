using System.Threading.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

/// <summary>A coalescing in-memory notice for the dispatch worker, like WhatsAppInboundSignal; the worker still polls the table.</summary>
internal sealed class HelpdeskDispatchSignal : IHelpdeskDispatchSignal
{
    private readonly Channel<bool> notices = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    public void Notify() => notices.Writer.TryWrite(true);
}
