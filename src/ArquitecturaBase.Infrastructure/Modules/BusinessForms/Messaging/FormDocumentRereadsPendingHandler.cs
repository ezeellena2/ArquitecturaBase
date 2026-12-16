using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Messaging;

/// <summary>
/// Adaptador de RabbitMQ para <see cref="FormDocumentRereadsPending"/> (ADR 0050, MW4): corre una vuelta de relectura de documentos y, si
/// queda otro lote listo o diferido por reserva/cuota, pide el siguiente aviso enseguida o programado.
/// </summary>
public sealed class FormDocumentRereadsPendingHandler(IFormDocumentRereadRoundService service)
{
    public Task<TimeSpan?> HandleAsync(FormDocumentRereadsPending message, CancellationToken cancellationToken) =>
        service.ProcessNextAsync(cancellationToken);
}
