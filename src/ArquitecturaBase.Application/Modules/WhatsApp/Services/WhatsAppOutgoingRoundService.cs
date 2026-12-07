using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// La vuelta de la salida de un contacto (ADR 0039, MW2d): manda su próximo envío y dice cuándo hace falta otra. El ritmo de la
/// persona (<see cref="WhatsAppDispatchPacing.RecipientWait"/>) espera acá, en memoria, una sola vez por paso, y vuelve enseguida;
/// un reintento o la recuperación de un envío que quedó en curso vuelven como un plazo, que el handler programa. No guarda: lee.
/// </summary>
internal sealed class WhatsAppOutgoingRoundService(
    IWhatsAppOutgoingProcessor processor,
    IWhatsAppOutgoingQueueReader queue,
    TimeProvider timeProvider)
    : IWhatsAppOutgoingRoundService
{
    public async Task<TimeSpan?> ProcessContactAsync(Guid contactId, CancellationToken cancellationToken)
    {
        await processor.RunContactAsync(contactId, cancellationToken);
        if (await queue.FindNextDispatchAtAsync(contactId, cancellationToken) is not { } due)
        {
            return null;
        }

        var wait = due - timeProvider.GetUtcNow().UtcDateTime;
        if (wait > WhatsAppDispatchPacing.RecipientWait)
        {
            return wait;
        }

        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait, timeProvider, cancellationToken);
        }

        return TimeSpan.Zero;
    }
}
