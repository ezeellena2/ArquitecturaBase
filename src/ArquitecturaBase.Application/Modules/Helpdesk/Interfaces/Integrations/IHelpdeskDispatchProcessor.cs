namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;

/// <summary>
/// Corre los pasos de reserva, clasificación, efecto en Jira y confirmación de pedidos y respuestas de Soporte, cada uno en su scope
/// (MW5, ADR 0039).
/// </summary>
public interface IHelpdeskDispatchProcessor
{
    Task DispatchClassifiedAsync(Guid requestId, CancellationToken cancellationToken);

    Task ProcessDueAsync(CancellationToken cancellationToken);
}
