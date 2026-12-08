using ArquitecturaBase.Application.Common.Exceptions;
using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// El alta de un pedido (ADR 0036, ADR 0039): valida, sube las capturas antes del límite (<see cref="HelpdeskRequestRecorder"/>),
/// guarda el pedido, sus archivos y el aviso del outbox en un solo límite, y lee la fila hasta <see cref="CreationWait"/>: el
/// ticket se crea en segundo plano, y la respuesta es «Recibido» con su clave si el ticket y sus capturas llegaron a Jira a
/// tiempo. La clave sola no corta la espera.
/// </summary>
internal sealed class HelpdeskRequestService(
    IRequestValidator validator,
    ICurrentUser currentUser,
    HelpdeskRequestRecorder recorder,
    IHelpdeskRequestReader reader,
    IMessageOutbox outbox,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<HelpdeskRequestService> logger) : IHelpdeskRequestService
{
    /// <summary>Lo que el alta espera que el pedido quede «Recibido» antes de responder «Enviando».</summary>
    internal static readonly TimeSpan CreationWait = TimeSpan.FromSeconds(5);

    internal static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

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

            return await WaitForTicketAsync(created.Value.Id, cancellationToken);
        });
    }

    // Reads the row on the injected clock until it stops being «Enviando» or the wait is over. The key alone is not enough:
    // the worker saves it before uploading the screenshots and marks the request received in a later boundary.
    private async Task<Result<HelpdeskRequestResponse>> WaitForTicketAsync(Guid requestId, CancellationToken cancellationToken)
    {
        var deadline = timeProvider.GetUtcNow() + CreationWait;
        while (true)
        {
            var row = await reader.FindAsync(requestId, cancellationToken)
                ?? throw new InvalidOperationException("The support request just saved cannot be read.");
            if (row.State != HelpdeskRequestCodes.Sending || timeProvider.GetUtcNow() >= deadline) return row;
            await Task.Delay(PollInterval, timeProvider, cancellationToken);
        }
    }
}
