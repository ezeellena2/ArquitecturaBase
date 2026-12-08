namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>
/// Conduce una vuelta del despacho de pedidos y respuestas de Soporte a Jira y decide cuándo programar la siguiente revisión en
/// Wolverine, sin bucles de espera fija (MW5, ADR 0039).
/// </summary>
public interface IHelpdeskDispatchRoundService
{
    Task<TimeSpan?> RunAsync(Guid? classifiedRequestId, CancellationToken cancellationToken);
}
