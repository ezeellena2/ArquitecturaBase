using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using Wolverine;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Messaging;

/// <summary>
/// Adaptador de Wolverine para <see cref="FormPublicationsPending"/> (ADR 0039, MW4): corre una vuelta de publicación de formularios y, si
/// queda otra operación lista o esperando su próxima verificación, pide el próximo aviso.
/// </summary>
public sealed class FormPublicationsPendingHandler(IFormPublicationRoundService service)
{
    public async Task<object?> HandleAsync(FormPublicationsPending message, CancellationToken cancellationToken) =>
        await service.ProcessNextAsync(message.OperationId, cancellationToken) switch
        {
            null => null,
            { } delay when delay <= TimeSpan.Zero => new FormPublicationsPending(),
            { } delay => new FormPublicationsPending().DelayedFor(delay),
        };
}
