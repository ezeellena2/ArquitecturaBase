using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// Borra un pedido cerrado de la app (ADR 0036, fase 3): quien lo pidió borra los suyos y quien tiene <c>helpdesk.delete</c>
/// los de cualquiera; para otra persona, o si no existe, responde 404 como el detalle. En un solo límite bloquea la fila,
/// comprueba que el ticket esté cerrado («Resuelto» sin respuestas pendientes o «Eliminado en Jira»; si no, 409) y borra el pedido
/// con sus respuestas, comentarios, adjuntos y filas <c>StoredFile</c>; los objetos del Storage los purga la limpieza de archivos
/// privados.
/// </summary>
internal sealed partial class HelpdeskRequestDeleteService(
    IHelpdeskRequestRepository repository,
    IHelpdeskReplyRepository replies,
    ICurrentUser currentUser,
    IPermissionService permissions,
    IUnitOfWork unitOfWork,
    ILogger<HelpdeskRequestDeleteService> logger) : IHelpdeskRequestDeleteService
{
    public Task<Result> DeleteAsync(Guid requestId, CancellationToken cancellationToken) =>
        OperationLog.RunAsync(logger, "DeleteHelpdeskRequest", async () =>
        {
            if (currentUser.UserId is not { } userId) return HelpdeskRequestErrors.NotFound;
            var canDeleteAll = await permissions.HasPermissionAsync(userId, HelpdeskPermissions.Delete, cancellationToken);

            var result = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                await repository.LockAsync(requestId, ct);
                var request = await repository.GetAsync(requestId, ct);
                if (request is null) return HelpdeskRequestErrors.NotFound;

                var hasUnsentReplies = request.TicketStatus != HelpdeskTicketStatus.Deleted
                    && await replies.ExistsUnsentAsync(requestId, ct);
                var allowed = request.EnsureCanDelete(userId, canDeleteAll, hasUnsentReplies);
                if (allowed.IsFailure) return allowed;

                await repository.RemoveAsync(request, ct);
                return Result.Success();
            }, CommitPolicy.OnSuccess, cancellationToken);

            if (result.IsSuccess) Deleted(logger, requestId, userId);
            return result;
        });

    [LoggerMessage(Level = LogLevel.Information, Message = "Helpdesk request {RequestId} deleted by user {ActorUserId}")]
    private static partial void Deleted(ILogger logger, Guid requestId, Guid actorUserId);
}
