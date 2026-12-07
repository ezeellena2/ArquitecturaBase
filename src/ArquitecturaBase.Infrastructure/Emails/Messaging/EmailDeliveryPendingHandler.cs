using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Models.Emails;
using Wolverine;

namespace ArquitecturaBase.Infrastructure.Emails.Messaging;

/// <summary>
/// Manda el próximo correo listo cuando llega su aviso (ADR 0039, MW3), en lugar del worker que revisaba la base cada 0,5 s. Corre de
/// a uno en su cola secuencial; si la vuelta dice que queda otro o hace falta esperar un reintento, se vuelve a encolar enseguida o
/// programado.
/// </summary>
public sealed class EmailDeliveryPendingHandler(IEmailDeliveryRoundService rounds)
{
    public async Task<object?> HandleAsync(EmailDeliveryPending message, CancellationToken cancellationToken)
    {
        var next = await rounds.ProcessNextAsync(cancellationToken);

        return next switch
        {
            null => null,
            { } delay when delay <= TimeSpan.Zero => message,
            { } delay => message.DelayedFor(delay),
        };
    }
}
