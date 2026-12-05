using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// El alta de la respuesta de quien pidió o quien sigue el pedido, y la de «¿Se arregló?» (fase 6): valida, y en un solo límite
/// delega en <see cref="HelpdeskReplyRecorder"/> para guardar la respuesta «Enviando»; después del commit despierta al worker,
/// que la manda a Jira.
/// </summary>
internal sealed class HelpdeskReplyService(
    IRequestValidator validator,
    ICurrentUser currentUser,
    HelpdeskReplyRecorder recorder,
    IHelpdeskDispatchSignal signal,
    IUnitOfWork unitOfWork,
    ILogger<HelpdeskReplyService> logger) : IHelpdeskReplyService
{
    public Task<Result<HelpdeskMessageResponse>> CreateAsync(Guid requestId, ReplyToHelpdeskRequestRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return OperationLog.RunAsync<Result<HelpdeskMessageResponse>>(logger, "CreateHelpdeskReply", async () =>
        {
            if (await validator.ValidateAsync(request, cancellationToken) is { } validationError) return validationError;
            var userId = currentUser.UserId ?? throw new InvalidOperationException("Replying to a support request needs a signed-in user.");

            var created = await unitOfWork.ExecuteInTransactionAsync(
                ct => recorder.RecordAsync(requestId, userId, request.Text, ct),
                CommitPolicy.OnSuccess,
                cancellationToken);
            if (created.IsFailure) return created;

            signal.Notify();
            return created;
        });
    }

    public Task<Result<HelpdeskMessageResponse>> ConfirmAsync(Guid requestId, ConfirmHelpdeskRequestRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return OperationLog.RunAsync<Result<HelpdeskMessageResponse>>(logger, "ConfirmHelpdeskRequest", async () =>
        {
            if (await validator.ValidateAsync(request, cancellationToken) is { } validationError) return validationError;
            var userId = currentUser.UserId ?? throw new InvalidOperationException("Confirming a support request needs a signed-in user.");

            var confirmed = await unitOfWork.ExecuteInTransactionAsync(
                ct => recorder.RecordConfirmationAsync(requestId, userId, request.Fixed!.Value, request.Text, ct),
                CommitPolicy.OnSuccess,
                cancellationToken);
            if (confirmed.IsFailure) return confirmed;

            signal.Notify();
            return confirmed;
        });
    }
}
