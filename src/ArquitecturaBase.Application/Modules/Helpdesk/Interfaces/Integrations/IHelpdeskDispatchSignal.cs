namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;

/// <summary>
/// Le avisa al worker del envío que hay un pedido nuevo, después del commit del alta (hasta MW5, ADR 0039).
/// Es un aviso en memoria: si se pierde (otro host, un reinicio), la revisión periódica de la tabla encuentra el pedido.
/// </summary>
public interface IHelpdeskDispatchSignal
{
    /// <summary>Nunca espera. Varios avisos seguidos despiertan al worker una sola vez.</summary>
    void Notify();
}
