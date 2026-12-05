using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// Los límites de la clasificación con IA antes del alta (<see cref="HelpdeskClassificationService"/> los corre en orden, fase 5).
/// Cada uno toma el pedido, comprueba que la reserva siga siendo propia, como la confirmación del envío, y aplica la regla del
/// pedido: así el resultado tardío de una reserva vencida no cambia la clasificación que decidió otro host.
/// </summary>
internal sealed class HelpdeskClassificationSteps(
    IHelpdeskRequestRepository requests,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IHelpdeskClassificationSteps
{
    public Task<Result<HelpdeskClassificationStepResponse>> MarkUnclassifiedAsync(HelpdeskDispatchWorkResponse work, HelpdeskUnclassifiedReason reason,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        return unitOfWork.ExecuteInTransactionAsync<Result<HelpdeskClassificationStepResponse>>(async ct =>
        {
            if (await ReservedAsync(work, ct) is not { } request) return HelpdeskRequestErrors.Reserved;
            var unclassified = request.MarkUnclassified(reason);
            if (unclassified.IsFailure) return unclassified.Error;
            return ClassificationOf(request);
        }, CommitPolicy.OnSuccess, cancellationToken);
    }

    public Task<Result<HelpdeskClassificationStepResponse>> RequestAsync(HelpdeskDispatchWorkResponse work, HelpdeskClassificationOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(options);
        return unitOfWork.ExecuteInTransactionAsync<Result<HelpdeskClassificationStepResponse>>(async ct =>
        {
            if (await ReservedAsync(work, ct) is not { } request) return HelpdeskRequestErrors.Reserved;
            var requested = request.RequestClassification(Guid.CreateVersion7(), options, timeProvider.GetUtcNow().UtcDateTime);
            if (requested.IsFailure) return requested.Error;

            // Built from what is saved: asking again later, or from another host, gives the same request with the same id.
            if (HelpdeskClassificationRequestPolicy.Request(request) is { } operation) return new HelpdeskClassificationStepResponse(null, operation);

            // The options alone do not fit what the assistant reads: nothing is asked, and their sizes go to the log, never their content.
            var unclassified = request.MarkUnclassified(HelpdeskUnclassifiedReason.OptionsTooLong);
            if (unclassified.IsFailure) return unclassified.Error;
            return ClassificationOf(request) with { OversizedOptions = HelpdeskClassificationRequestPolicy.SizeOf(request) };
        }, CommitPolicy.OnSuccess, cancellationToken);
    }

    public Task<Result<HelpdeskClassificationStepResponse>> ClassifyAsync(HelpdeskDispatchWorkResponse work, HelpdeskClassificationProposalPayload? proposal,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        return unitOfWork.ExecuteInTransactionAsync<Result<HelpdeskClassificationStepResponse>>(async ct =>
        {
            if (await ReservedAsync(work, ct) is not { } request) return HelpdeskRequestErrors.Reserved;

            // The capability already checked the proposal against the stored options; the request checks it again when saving it.
            if (proposal is null || request.Classify(proposal.Component?.Id, proposal.Priority?.Id, proposal.Reason).IsFailure)
            {
                var unclassified = request.MarkUnclassified(HelpdeskUnclassifiedReason.AssistantFailed);
                if (unclassified.IsFailure) return unclassified.Error;
            }

            return ClassificationOf(request);
        }, CommitPolicy.OnSuccess, cancellationToken);
    }

    private async Task<HelpdeskRequest?> ReservedAsync(HelpdeskDispatchWorkResponse work, CancellationToken ct) =>
        await requests.GetAsync(work.RequestId, ct) is { } request && request.IsReservedBy(work.Owner, timeProvider.GetUtcNow().UtcDateTime)
            ? request
            : null;

    private static HelpdeskClassificationStepResponse ClassificationOf(HelpdeskRequest request) =>
        new(HelpdeskTicketClassification.Of(request) ?? throw new InvalidOperationException("The classification of the request was not decided."));
}
