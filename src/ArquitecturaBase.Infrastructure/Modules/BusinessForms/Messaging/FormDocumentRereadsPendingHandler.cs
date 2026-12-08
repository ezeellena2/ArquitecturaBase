using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using Wolverine;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Messaging;

/// <summary>
/// Adaptador de Wolverine para <see cref="FormDocumentRereadsPending"/> (ADR 0039, MW4): corre una vuelta de relectura de documentos y, si
/// queda otro lote listo o diferido por reserva/cuota, pide el siguiente aviso enseguida o programado.
/// </summary>
public sealed class FormDocumentRereadsPendingHandler(IFormDocumentRereadRoundService service)
{
    public async Task<object?> HandleAsync(FormDocumentRereadsPending message, CancellationToken cancellationToken) =>
        await service.ProcessNextAsync(cancellationToken) switch
        {
            null => null,
            { } delay when delay <= TimeSpan.Zero => message,
            { } delay => message.DelayedFor(delay),
        };
}
