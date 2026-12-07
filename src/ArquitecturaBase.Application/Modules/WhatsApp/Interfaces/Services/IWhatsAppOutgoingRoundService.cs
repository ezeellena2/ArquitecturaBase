namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

/// <summary>
/// La vuelta de la salida de un contacto (ADR 0039, MW2d): la corre el handler de su aviso, <c>WhatsAppOutgoingPending</c>.
/// </summary>
public interface IWhatsAppOutgoingRoundService
{
    /// <summary>
    /// Manda el próximo envío del contacto, si puede salir, y dice cuándo hace falta otra vuelta: null si no queda nada, cero
    /// enseguida (después de esperar en memoria el ritmo de la persona) o un plazo, que se programa.
    /// </summary>
    Task<TimeSpan?> ProcessContactAsync(Guid contactId, CancellationToken cancellationToken);
}
