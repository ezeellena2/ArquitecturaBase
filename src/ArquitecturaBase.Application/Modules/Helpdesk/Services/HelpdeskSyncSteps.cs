using ArquitecturaBase.Application.Interfaces.Integrations.Notifications;
using ArquitecturaBase.Application.Models.Notifications;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// Los límites de la consulta a Jira (<see cref="HelpdeskSyncService"/> los corre en orden). Reservar toma la fila de
/// <see cref="HelpdeskSync"/>, una sola por base, y decide si toca: así hay una consulta por minuto aunque haya varios hosts.
/// Guardar la toma otra vez y, si ninguna consulta más nueva guardó antes, aplica a cada pedido el estado y los comentarios de
/// su ticket; anotar el fallo no toca los pedidos. Los logs llevan cantidades, nunca los textos de los comentarios.
/// </summary>
internal sealed partial class HelpdeskSyncSteps(
    IHelpdeskSyncRepository syncs,
    IHelpdeskRequestRepository requests,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<HelpdeskSyncSteps> logger,
    ILiveNoticeOutbox? notices = null) : IHelpdeskSyncSteps
{
    // Inside the minute it repeats the answer of the last query: an error if it failed, nothing to do if it worked.
    public Task<Result<HelpdeskSyncQueryResponse?>> ReserveAsync(CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync<Result<HelpdeskSyncQueryResponse?>>(async ct =>
        {
            var sync = await syncs.GetLockedAsync(ct);
            var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
            var started = sync.Start(nowUtc);
            if (started.IsSuccess) return Result.Success<HelpdeskSyncQueryResponse?>(new HelpdeskSyncQueryResponse(nowUtc, started.Value));

            return sync.LastQueryFailed
                ? Result.Failure<HelpdeskSyncQueryResponse?>(HelpdeskSyncErrors.JiraUnavailable)
                : Result.Success<HelpdeskSyncQueryResponse?>(null);
        }, CommitPolicy.OnSuccess, cancellationToken);

    public Task<Result> FailAsync(HelpdeskSyncQueryResponse query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        return unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            (await syncs.GetLockedAsync(ct)).Fail(query.StartedAtUtc);
            return Result.Success();
        }, CommitPolicy.OnSuccess, cancellationToken);
    }

    public Task<Result> SaveAsync(HelpdeskSyncQueryResponse query, IReadOnlyList<HelpdeskSyncedTicketResponse> tickets,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(tickets);
        return unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            // A query that started later already saved: what this one brought is older, so it is dropped.
            var sync = await syncs.GetLockedAsync(ct);
            if (!sync.Complete(query.StartedAtUtc))
            {
                OlderQueryDropped(logger);
                return Result.Success();
            }

            var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
            var byKey = tickets.ToDictionary(ticket => ticket.Key, StringComparer.Ordinal);
            var affected = await requests.ListForSyncAsync([.. byKey.Keys], ct);
            var changed = false;
            foreach (var request in affected)
            {
                var ticket = byKey[request.TicketKey!];
                changed |= request.SyncTicket(ticket.Status, ticket.Comments, nowUtc, ticket.StatusCategoryChangedAtUtc);
            }

            if (changed) RecordChanges(sync);
            Applied(logger, changed ? LogLevel.Information : LogLevel.Debug, byKey.Count, affected.Count);
            return Result.Success();
        }, CommitPolicy.OnSuccess, cancellationToken);
    }

    public Task<Result> MarkDeletedAsync(Guid requestId, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var sync = await syncs.GetLockedAsync(ct);
            await requests.LockAsync(requestId, ct);
            var request = await requests.GetAsync(requestId, ct);
            if (request?.TicketKey is not { } ticketKey) return Result.Success();

            if (!request.MarkDeletedInJira(timeProvider.GetUtcNow().UtcDateTime)) return Result.Success();

            RecordChanges(sync);
            MarkedDeleted(logger, requestId, ticketKey);
            return Result.Success();
        }, CommitPolicy.OnSuccess, cancellationToken);

    public Task<Result<bool>> StartTicketCheckAsync(Guid requestId, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await requests.LockAsync(requestId, ct);
            var request = await requests.GetAsync(requestId, ct);
            return Result.Success(request is not null && request.StartTicketCheck(timeProvider.GetUtcNow().UtcDateTime));
        }, CommitPolicy.OnSuccess, cancellationToken);

    public Task<Result<HelpdeskSystemTicketCheckResponse?>> StartSystemTicketCheckAsync(string fingerprint, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        return unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            // Only a ticket that support may have resolved while nobody opened Soporte: a done or deleted one is already known.
            if (await requests.GetSystemByFingerprintAsync(fingerprint, ct) is not { TicketKey: { } ticketKey } request
                || request.TicketStatus is HelpdeskTicketStatus.Done or HelpdeskTicketStatus.Deleted
                || !request.StartTicketCheck(timeProvider.GetUtcNow().UtcDateTime))
            {
                return Result.Success<HelpdeskSystemTicketCheckResponse?>(null);
            }

            return Result.Success<HelpdeskSystemTicketCheckResponse?>(new HelpdeskSystemTicketCheckResponse(request.Id, ticketKey));
        }, CommitPolicy.OnSuccess, cancellationToken);
    }

    public Task<Result> ApplyTicketAsync(Guid requestId, HelpdeskSyncedTicketResponse ticket, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        return unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var sync = await syncs.GetLockedAsync(ct);
            await requests.LockAsync(requestId, ct);
            var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
            var affected = await requests.ListForSyncAsync([ticket.Key], ct);
            var changed = false;
            foreach (var request in affected)
            {
                changed |= request.SyncTicket(ticket.Status, ticket.Comments, nowUtc, ticket.StatusCategoryChangedAtUtc);
            }

            if (changed) RecordChanges(sync);
            Applied(logger, changed ? LogLevel.Information : LogLevel.Debug, 1, affected.Count);
            return Result.Success();
        }, CommitPolicy.OnSuccess, cancellationToken);
    }

    private void RecordChanges(HelpdeskSync sync)
    {
        sync.RecordChanges();
        if (sync.PendingRequestId is null) notices?.Publish(LiveNotice.Permitted(HelpdeskLiveNotices.Sync));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "A newer helpdesk query already saved; this one is dropped")]
    private static partial void OlderQueryDropped(ILogger logger);

    // M1: a query that changed nothing is an idle round of the job, in Debug.
    [LoggerMessage(Message = "Helpdesk query applied: {Tickets} changed tickets, {Requests} requests updated")]
    private static partial void Applied(ILogger logger, LogLevel level, int tickets, int requests);

    [LoggerMessage(Level = LogLevel.Information, Message = "Helpdesk request {RequestId} marked deleted because ticket {TicketKey} is missing in Jira")]
    private static partial void MarkedDeleted(ILogger logger, Guid requestId, string ticketKey);
}
