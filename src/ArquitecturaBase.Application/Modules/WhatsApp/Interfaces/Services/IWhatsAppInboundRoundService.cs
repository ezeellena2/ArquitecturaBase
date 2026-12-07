namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

/// <summary>
/// La vuelta de la entrada de un contacto (ADR 0039): la corre el handler de su aviso, <c>WhatsAppInboundPending</c>. La
/// implementación está en Infrastructure porque corre cada paso en un scope propio, con la IA y Meta entre uno y otro.
/// </summary>
public interface IWhatsAppInboundRoundService
{
    /// <summary>
    /// Procesa lo pendiente del contacto y dice cuándo hace falta otra vuelta: null si no queda nada, cero enseguida (después de
    /// una espera corta en memoria, como la ráfaga del agente) o un plazo, que se programa.
    /// </summary>
    Task<TimeSpan?> ProcessContactAsync(Guid contactId, CancellationToken cancellationToken);
}
