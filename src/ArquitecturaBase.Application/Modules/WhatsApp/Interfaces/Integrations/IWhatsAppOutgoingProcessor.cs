namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;

/// <summary>
/// Manda el próximo envío de un contacto: recupera el que quedó a medias, reserva la cabeza de su chat, toma el turno de escribirle
/// a esa persona y llama a Meta, cada paso en su propio scope. Lo implementa Infrastructure; cuándo vuelve el contacto lo decide
/// <c>IWhatsAppOutgoingRoundService</c> (ADR 0039, MW2d). Dice si hubo progreso: un envío que salió, falló o volvió a la cola.
/// </summary>
public interface IWhatsAppOutgoingProcessor
{
    Task<bool> RunContactAsync(Guid contactId, CancellationToken cancellationToken);
}
