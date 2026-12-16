using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Messaging;

/// <summary>
/// Adaptador de RabbitMQ para <see cref="FormActionsPending"/> (ADR 0050, MW4): procesa el lote de acciones listas y, si quedó un dependiente
/// desbloqueado o una consulta futura, pide el próximo aviso enseguida o programado.
/// </summary>
public sealed class FormActionsPendingHandler(IFormActionRoundService service)
{
    public Task<TimeSpan?> HandleAsync(FormActionsPending message, CancellationToken cancellationToken) =>
        service.ProcessNextAsync(cancellationToken);
}
