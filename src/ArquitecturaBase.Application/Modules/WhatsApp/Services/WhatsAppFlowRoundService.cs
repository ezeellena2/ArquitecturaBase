using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppFlowRoundService(
    IWhatsAppFlowProcessor processor,
    IWhatsAppFlowReader reader,
    TimeProvider timeProvider)
    : IWhatsAppFlowRoundService
{
    private static readonly TimeSpan FallbackRetryDelay = TimeSpan.FromSeconds(30);

    public async Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken)
    {
        bool progressed;
        DateTime? nextDue;
        try
        {
            progressed = await processor.ProcessNextAsync(null, cancellationToken);
            nextDue = await reader.FindNextPublicationCheckAtAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new InvalidOperationException($"WhatsApp Flow round failed ({exception.GetType().Name}).");
        }

        if (nextDue is not { } due)
        {
            return null;
        }

        var wait = due - timeProvider.GetUtcNow().UtcDateTime;
        return wait <= TimeSpan.Zero ? (progressed ? TimeSpan.Zero : FallbackRetryDelay) : wait;
    }
}
