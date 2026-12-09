using ArquitecturaBase.Application.Common.Exceptions;
using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// El alta del pedido confirma sus archivos y su aviso durable en un solo límite. El despacho a Jira corre después.
/// </summary>
internal sealed class HelpdeskRequestService(
    IRequestValidator validator,
    ICurrentUser currentUser,
    HelpdeskRequestRecorder recorder,
    IMessageOutbox outbox,
    IUnitOfWork unitOfWork,
    ILogger<HelpdeskRequestService> logger) : IHelpdeskRequestService
{
    public Task<Result<HelpdeskRequestResponse>> CreateAsync(CreateHelpdeskRequestRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return OperationLog.RunAsync<Result<HelpdeskRequestResponse>>(logger, "CreateHelpdeskRequest", async () =>
        {
            if (await validator.ValidateAsync(request, cancellationToken) is { } validationError) return validationError;
            var userId = currentUser.UserId ?? throw new InvalidOperationException("Creating a support request needs a signed-in user.");
            var prepared = await recorder.PrepareAsync(userId, request.Captures, request.VideoKey, cancellationToken);
            if (prepared.IsFailure) return prepared.Error;

            Result<HelpdeskRequest> created;
            try
            {
                created = await unitOfWork.ExecuteInTransactionAsync<Result<HelpdeskRequest>>(
                    _ =>
                    {
                        var recorded = recorder.Record(request, prepared.Value);
                        if (recorded.IsSuccess) outbox.Publish(new HelpdeskDispatchesPending());
                        return Task.FromResult(recorded);
                    },
                    CommitPolicy.OnSuccess,
                    cancellationToken);
            }
            catch (UniqueConstraintViolationException) when (request.VideoKey is not null)
            {
                return FieldErrors.On(HelpdeskRequestErrors.VideoKeyInvalid, "videoKey");
            }

            if (created.IsFailure) return created.Error;

            var saved = created.Value;
            return new HelpdeskRequestResponse(saved.Id, saved.TicketKey, HelpdeskRequestCodes.Of(saved.Type), saved.Title,
                saved.CreatedAtUtc, HelpdeskRequestCodes.Of(saved.State));
        });
    }
}
