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
/// Los pedidos «Sistema» (fase 6, JT64), uno por falla distinta (su huella), en un solo límite por falla. Antes de leer toma los locks
/// de la huella y de los nuevos del día: dos hosts con la misma falla se turnan, y el tope del día UTC de la falla
/// (<see cref="HelpdeskRequest.MaxNewSystemRequestsPerDay"/>) se cuenta y se cumple de a uno aunque haya varios. La primera vez crea el
/// «Problema» sin persona, si el día no llegó al tope: lo que no entra se descarta y queda en los logs. Si ya existe, lo lee con su fila
/// tomada y llama a <see cref="HelpdeskRequest.Recur"/>: con el ticket «Listo» deja la respuesta «Volvió a pasar», que reabre el ticket
/// en el envío; si no, sólo la cuenta. El estado del ticket es el guardado: el worker lo pregunta antes a Jira, una vez por minuto como
/// mucho, con la consulta puntual (<c>IHelpdeskSyncService.RefreshSystemTicketAsync</c>). El pedido no ve sus respuestas, así que la
/// falla que vuelve otra vez antes de que el envío lo reabra sólo se cuenta: un «Volvió a pasar» por resolución. Después del commit
/// despierta al envío si hay algo para mandar. Sus logs llevan el id del pedido y la huella, nunca un dato de la falla.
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
        var day = failure.OccurredAtUtc.Date;
        await requests.LockSystemFailureAsync(fingerprint, day, ct);
        if (await requests.GetSystemByFingerprintAsync(fingerprint, ct) is not { } request)
        {
            if (await requests.CountSystemCreatedSinceAsync(day, ct) >= HelpdeskRequest.MaxNewSystemRequestsPerDay)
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
