using ArquitecturaBase.Application.Common.Exceptions;
using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// Sumarse a un pedido abierto con «A mí también me pasa» (ADR 0036, fase 4): valida, en un solo límite agrega al seguidor y la
/// adhesión «Enviando» en la cola de respuestas, y después del commit despierta al worker.
/// </summary>
internal sealed class HelpdeskJoinService(
    IRequestValidator validator,
    ICurrentUser currentUser,
    HelpdeskReplyRecorder recorder,
    IHelpdeskDispatchSignal signal,
    IUnitOfWork unitOfWork,
    ILogger<HelpdeskJoinService> logger) : IHelpdeskJoinService
{
    public Task<Result<HelpdeskMessageResponse>> JoinAsync(Guid requestId, JoinHelpdeskRequestRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return OperationLog.RunAsync<Result<HelpdeskMessageResponse>>(logger, "JoinHelpdeskRequest", async () =>
        {
            if (await validator.ValidateAsync(request, cancellationToken) is { } validationError) return validationError;
            var userId = currentUser.UserId ?? throw new InvalidOperationException("Joining a support request needs a signed-in user.");

            Result<HelpdeskMessageResponse> joined;
            try
            {
                joined = await unitOfWork.ExecuteInTransactionAsync(
                    ct => recorder.RecordJoinAsync(requestId, userId, request, ct),
                    CommitPolicy.OnSuccess,
                    cancellationToken);
            }
            catch (UniqueConstraintViolationException)
            {
                return HelpdeskRequestErrors.AlreadyJoined;
            }

            if (joined.IsFailure) return joined;

            signal.Notify();
            return joined;
        });
    }
}
