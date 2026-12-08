using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// El alta de la respuesta de quien pidió o quien sigue el pedido, y la de «¿Se arregló?» (fase 6, ADR 0039): valida, y en un
/// solo límite delega en <see cref="HelpdeskReplyRecorder"/> para guardar la respuesta «Enviando» y publica el aviso en el
/// outbox para que Wolverine la mande a Jira al confirmar.
/// </summary>
internal sealed class HelpdeskReplyService(
    IRequestValidator validator,
    ICurrentUser currentUser,
    HelpdeskReplyRecorder recorder,
    IMessageOutbox outbox,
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

            return await unitOfWork.ExecuteInTransactionAsync(
                async ct =>
                {
                    var recorded = await recorder.RecordAsync(requestId, userId, request.Text, ct);
                    if (recorded.IsSuccess) outbox.Publish(new HelpdeskDispatchesPending());
                    return recorded;
                },
                CommitPolicy.OnSuccess,
                cancellationToken);
        });
    }

    public Task<Result<HelpdeskMessageResponse>> ConfirmAsync(Guid requestId, ConfirmHelpdeskRequestRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return OperationLog.RunAsync<Result<HelpdeskMessageResponse>>(logger, "ConfirmHelpdeskRequest", async () =>
        {
            if (await validator.ValidateAsync(request, cancellationToken) is { } validationError) return validationError;
            var userId = currentUser.UserId ?? throw new InvalidOperationException("Confirming a support request needs a signed-in user.");

            return await unitOfWork.ExecuteInTransactionAsync(
                async ct =>
                {
                    var recorded = await recorder.RecordConfirmationAsync(requestId, userId, request.Fixed!.Value, request.Text, ct);
                    if (recorded.IsSuccess) outbox.Publish(new HelpdeskDispatchesPending());
                    return recorded;
                },
                CommitPolicy.OnSuccess,
                cancellationToken);
        });
    }
}
