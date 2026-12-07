using ArquitecturaBase.Application.Interfaces.Integrations.Emails;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Interfaces.Services;

namespace ArquitecturaBase.Application.Services.Delivery;

/// <summary>
/// La vuelta de la cola de correo (ADR 0039, MW3): manda el siguiente correo listo y dice cuándo hace falta otra. Un reintento corto
/// (<see cref="ShortWait"/>) espera acá en memoria una sola vez por paso y vuelve enseguida; uno más largo vuelve como un plazo que
/// el handler programa en Wolverine. Ninguna excepción de terceros escapa con su texto (H10). No guarda: observa.
/// </summary>
internal sealed class EmailDeliveryRoundService(
    IEmailDeliveryProcessor processor,
    IDeliveryReader deliveries,
    TimeProvider timeProvider)
    : IEmailDeliveryRoundService
{
    public const string Channel = IEmailDeliveryRoundService.Channel;

    internal static readonly IReadOnlyCollection<string> MessageTypes = IEmailDeliveryRoundService.MessageTypes;
    internal static readonly TimeSpan ShortWait = TimeSpan.FromSeconds(5);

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
            throw new InvalidOperationException($"Email delivery round failed ({exception.GetType().Name}).");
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
