namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;

/// <summary>
/// Le avisa al procesador de los mensajes entrantes que hay mensajes pendientes (sección 7 del spec del ingreso con
/// WhatsApp). Lo despiertan el webhook, después de guardar, así el procesador encuentra las filas, y los cierres del
/// motor del asistente o del chat manual. Es un aviso en memoria: si se pierde (la app se reinicia, o el aviso llega a
/// otra instancia), la revisión periódica de la tabla sigue de respaldo y encuentra igual los mensajes pendientes.
/// </summary>
public interface IWhatsAppInboundSignal
{
    /// <summary>Nunca espera. Varios avisos seguidos despiertan al procesador una sola vez.</summary>
    void Notify();
}
