using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// Los pedidos «Sistema» (fase 6, JT64), uno por falla distinta (su huella), en un solo límite por falla. La primera vez crea el
/// «Problema» sin persona, si el día UTC de la falla no llegó al tope (<see cref="HelpdeskRequest.MaxNewSystemRequestsPerDay"/>): lo
/// que no entra se descarta y queda en los logs. Si ya existe, toma su fila (dos hosts con la misma falla se turnan) y llama a
/// <see cref="HelpdeskRequest.Recur"/>: con el ticket «Listo» deja la respuesta «Volvió a pasar», que reabre el ticket en el envío; si
/// no, sólo la cuenta. El pedido no ve sus respuestas, así que la falla que vuelve otra vez antes de que el envío lo reabra (o después
/// de que lo encontró ya abierto, hasta que una consulta traiga el estado nuevo) sólo se cuenta: un «Volvió a pasar» por resolución.
/// Después del commit despierta al envío si hay algo para mandar. Sus logs llevan el id del pedido y la huella, nunca un dato de la falla.
/// </summary>
internal sealed partial class HelpdeskSystemRequestService(
    IHelpdeskRequestRepository requests,
    IHelpdeskReplyRepository replies,
    IHelpdeskAppVersion appVersion,
    IHelpdeskDispatchSignal signal,
    IUnitOfWork unitOfWork,
    ILogger<HelpdeskSystemRequestService> logger) : IHelpdeskSystemRequestService
{
    public Task<Result> RecordAsync(HelpdeskFailure failure, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return OperationLog.RunAsync<Result>(logger, "RecordHelpdeskFailure", async () =>
        {
            var recorded = await unitOfWork.ExecuteInTransactionAsync(ct => RecordCoreAsync(failure, ct), CommitPolicy.OnSuccess, cancellationToken);
            if (recorded.IsFailure) return recorded.Error;

            if (recorded.Value) signal.Notify();
            return Result.Success();
        });
    }

    // Whether the dispatch has something new to send: the request, or the reply that reopens its ticket.
    private async Task<Result<bool>> RecordCoreAsync(HelpdeskFailure failure, CancellationToken ct)
    {
        var fingerprint = failure.Fingerprint;
        if (await requests.GetSystemByFingerprintAsync(fingerprint, ct) is not { } request)
        {
            if (await requests.CountSystemCreatedSinceAsync(failure.OccurredAtUtc.Date, ct) >= HelpdeskRequest.MaxNewSystemRequestsPerDay)
            {
                Discarded(logger, fingerprint);
                return false;
            }

            var created = HelpdeskRequest.CreateSystem(fingerprint, failure.Place, failure.FailureType, failure.TraceId, appVersion.Version,
                failure.OccurredAtUtc);
            if (created.IsFailure) return created.Error;

            requests.Add(created.Value);
            Created(logger, created.Value.Id, fingerprint);
            return true;
        }

        // The second host with the same failure waits here and then reads the reply the first one left. Its copy of the request may
        // be older: at worst it counts one occurrence less, which stays in the app.
        await requests.LockAsync(request.Id, ct);

        if (request.TicketStatus == HelpdeskTicketStatus.Done && await replies.ExistsRecurredSinceAsync(request.Id, request.ClosedAtUtc, ct))
        {
            request.RecordOccurrence();
            Counted(logger, request.Id, fingerprint);
            return false;
        }

        if (request.Recur(failure.TraceId, failure.OccurredAtUtc) is not { } reply)
        {
            Counted(logger, request.Id, fingerprint);
            return false;
        }

        replies.Add(reply);
        CameBack(logger, request.Id, fingerprint);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Helpdesk system request {RequestId} was created for failure {Fingerprint}")]
    private static partial void Created(ILogger logger, Guid requestId, string fingerprint);

    [LoggerMessage(Level = LogLevel.Information, Message = "Helpdesk system request {RequestId} counted another occurrence of failure {Fingerprint}")]
    private static partial void Counted(ILogger logger, Guid requestId, string fingerprint);

    [LoggerMessage(Level = LogLevel.Information, Message = "Failure {Fingerprint} came back after helpdesk system request {RequestId} was resolved; it is reopened")]
    private static partial void CameBack(ILogger logger, Guid requestId, string fingerprint);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failure {Fingerprint} was discarded: the helpdesk system requests of the day reached their cap")]
    private static partial void Discarded(ILogger logger, string fingerprint);
}
