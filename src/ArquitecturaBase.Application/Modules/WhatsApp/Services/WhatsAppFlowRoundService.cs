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
    public async Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken)
    {
        await processor.ProcessNextAsync(null, cancellationToken);
        if (await reader.FindNextPublicationCheckAtAsync(cancellationToken) is not { } due)
        {
            return null;
        }

        var wait = due - timeProvider.GetUtcNow().UtcDateTime;
        return wait <= TimeSpan.Zero ? TimeSpan.Zero : wait;
    }
}
