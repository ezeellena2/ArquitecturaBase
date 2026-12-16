using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Messaging;

/// <summary>
/// Adaptador de RabbitMQ para <see cref="FormPublicationsPending"/> (ADR 0050, MW4): corre una vuelta de publicación de formularios y, si
/// queda otra operación lista o esperando su próxima verificación, pide el próximo aviso.
/// </summary>
public sealed class FormPublicationsPendingHandler(IFormPublicationRoundService service)
{
    public Task<TimeSpan?> HandleAsync(FormPublicationsPending message, CancellationToken cancellationToken) =>
        service.ProcessNextAsync(message.OperationId, cancellationToken);
}
