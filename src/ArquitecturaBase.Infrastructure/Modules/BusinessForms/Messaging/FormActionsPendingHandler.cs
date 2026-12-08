using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using Wolverine;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Messaging;

/// <summary>
/// Adaptador de Wolverine para <see cref="FormActionsPending"/> (ADR 0039, MW4): procesa el lote de acciones listas y, si quedó un dependiente
/// desbloqueado o una consulta futura, pide el próximo aviso enseguida o programado.
/// </summary>
public sealed class FormActionsPendingHandler(IFormActionRoundService service)
{
    public async Task<object?> HandleAsync(FormActionsPending message, CancellationToken cancellationToken) =>
        await service.ProcessNextAsync(cancellationToken) switch
        {
            null => null,
            { } delay when delay <= TimeSpan.Zero => message,
            { } delay => message.DelayedFor(delay),
        };
}
