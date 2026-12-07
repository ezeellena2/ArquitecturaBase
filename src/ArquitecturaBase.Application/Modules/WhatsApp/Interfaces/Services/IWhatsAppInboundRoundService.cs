namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

/// <summary>
/// La vuelta de la entrada de un contacto (ADR 0039): la corre el handler de su aviso, <c>WhatsAppInboundPending</c>. Los pasos los
/// corre <c>IWhatsAppInboundProcessor</c>, en Infrastructure, cada uno en un scope propio, con la IA y Meta entre uno y otro.
/// </summary>
public interface IWhatsAppInboundRoundService
{
    /// <summary>
    /// Procesa lo pendiente del contacto y dice cuándo hace falta otra vuelta: null si no queda nada, cero enseguida (después de
    /// una espera corta en memoria, como la ráfaga del agente) o un plazo, que se programa.
    /// </summary>
    Task<TimeSpan?> ProcessContactAsync(Guid contactId, CancellationToken cancellationToken);
}
