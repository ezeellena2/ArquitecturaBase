using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// La vuelta de la cola de acceso de WhatsApp (ADR 0039, MW3): manda el siguiente código, invitación u orientación listo y dice cuándo
/// hace falta otra. El ritmo de 6 s de Meta (<see cref="ShortWait"/>) espera acá en memoria una sola vez por paso y vuelve enseguida;
/// una espera mayor vuelve como un plazo que el handler programa en Wolverine. Ninguna excepción de terceros escapa con su texto (H10).
/// </summary>
internal sealed class WhatsAppAccessRoundService(
    IWhatsAppAccessProcessor processor,
    IDeliveryReader deliveries,
    TimeProvider timeProvider)
    : IWhatsAppAccessRoundService
{
    public const string Channel = IWhatsAppAccessRoundService.Channel;

    public static readonly IReadOnlyCollection<string> MessageTypes = IWhatsAppAccessRoundService.MessageTypes;

    internal static readonly TimeSpan ShortWait = WhatsAppDispatchPacing.RecipientWait;

    public async Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken)
    {
        DateTime? nextDue;
        try
        {
            if (!await processor.RunNextAsync(cancellationToken))
            {
                return null;
            }

            nextDue = await deliveries.FindNextAvailableAtAsync(
                Channel, MessageTypes, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new InvalidOperationException($"WhatsApp access round failed ({exception.GetType().Name}).");
        }

        if (nextDue is not { } due)
        {
            return null;
        }

        var wait = due - timeProvider.GetUtcNow().UtcDateTime;
        if (wait > ShortWait)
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
