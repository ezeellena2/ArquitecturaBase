using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.Helpdesk.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// La clasificación con IA antes del alta (fase 5, JT50 a JT52), sin límite propio: corre en orden los de
/// <see cref="IHelpdeskClassificationSteps"/> y llama a la IA y a Jira entre medio, fuera de toda transacción. Sin la IA
/// disponible, sin componentes ni prioridades en Jira, con su lectura rechazada con certeza o con opciones que solas no entran en
/// lo que lee la IA, el ticket sale sin clasificar y sin esperar; si no se pueden leer por algo que puede pasar, el intento cuenta
/// como fallido, como el alta. Con ellas, guarda «pedida» y recién después pide la operación; mientras no termina, el intento
/// termina esperando y el worker la vuelve a mirar cada <see cref="HelpdeskRequest.ClassificationRecheckDelay"/>, con el contexto
/// con que se pidió. Siempre la lee primero: una propuesta válida clasifica aunque el worker la mire pasado el minuto, mientras
/// dura su contenido (<see cref="HelpdeskClassificationRequestPolicy.ReadMargin"/>). Cualquier otro final, o un motor que no la
/// acepta, deja el ticket sin clasificar, y pasado el minuto (<see cref="HelpdeskClassificationRequestPolicy.Wait"/>) la que sigue
/// en curso o no está la cancela, sin volver a pedirla. No usa el aviso de cierre del motor. Los logs llevan el id del pedido, los
/// códigos y los tamaños, nunca el texto, las opciones ni lo que propuso la IA.
/// </summary>
internal sealed partial class HelpdeskClassificationService(
    IHelpdeskClassificationSteps steps,
    IAssistantOperations assistant,
    IHelpdeskTicketClient tickets,
    TimeProvider timeProvider,
    ILogger<HelpdeskClassificationService> logger) : IHelpdeskClassificationService
{
    /// <summary>Lo que dice la disponibilidad de la IA cuando la instalación puede clasificar.</summary>
    public const string Available = "available";

    public async Task<HelpdeskClassificationResponse> ClassifyAsync(HelpdeskDispatchWorkResponse work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (work.TicketKey is not null
            || work.ClassificationState is not (HelpdeskClassificationState.Undecided or HelpdeskClassificationState.Requested))
        {
            return new HelpdeskClassificationResponse(work);
        }

        OperationLog.Handling(logger, "ClassifyHelpdeskRequest");
        var classified = work.ClassificationState == HelpdeskClassificationState.Undecided
            ? await DecideAsync(work, cancellationToken)
            : await AwaitAsync(work, cancellationToken);
        OperationLog.Handled(logger, "ClassifyHelpdeskRequest");
        return classified;
    }

    // «Pedida» is saved before the engine is asked: if the host stops in between, the next look asks again with the same request.
    private async Task<HelpdeskClassificationResponse> DecideAsync(HelpdeskDispatchWorkResponse work, CancellationToken cancellationToken)
    {
        var availability = await assistant.GetAvailabilityAsync(cancellationToken);
        if (availability.State != Available) return await UnclassifiedAsync(work, HelpdeskUnclassifiedReason.NoAssistant, cancellationToken);

        // The options its creation accepts: those of the issue type of the request.
        var listed = await tickets.ListClassificationOptionsAsync(work.Draft.Type, cancellationToken);
        if (listed is HelpdeskClassificationOptionsResult.Refused { StatusCode: var status })
        {
            // Certain: reading them again gives the same, so the ticket does not wait for retries that cannot classify it (JT52).
            OptionsRefused(logger, work.RequestId, status);
            return await UnclassifiedAsync(work, HelpdeskUnclassifiedReason.OptionsUnavailable, cancellationToken);
        }

        if (listed is not HelpdeskClassificationOptionsResult.Listed { Options: var options })
        {
            // 408, 429, 5xx or no answer may pass: the attempt counts as failed, as the creation, and waits for its retry.
            OptionsNotListed(logger, work.RequestId);
            return new HelpdeskClassificationResponse(work, HelpdeskDispatchOutcome.Failed);
        }

        if (options.Components.Count == 0 && options.Priorities.Count == 0)
        {
            return await UnclassifiedAsync(work, HelpdeskUnclassifiedReason.NoOptions, cancellationToken);
        }

        var requested = await steps.RequestAsync(work, options, cancellationToken);
        if (requested.IsFailure) return NotSaved(work, requested.Error);
        if (requested.Value.Operation is { } operation) return await SubmitAsync(work, operation, cancellationToken);

        // The options alone do not fit what the assistant reads: it was saved unclassified in the same boundary, with their sizes.
        if (requested.Value.OversizedOptions is { } size)
        {
            OptionsTooLong(logger, work.RequestId, size.Components, size.Priorities, size.ShortestTextLength,
                HelpdeskClassificationRequestPolicy.MaxTextLength);
        }

        Unclassified(logger, work.RequestId, HelpdeskUnclassifiedReason.OptionsTooLong);
        return Ready(work, requested.Value);
    }

    // The engine recognizes a repeated request by its id: asking again after a «not found» does not start a second operation.
    private async Task<HelpdeskClassificationResponse> SubmitAsync(HelpdeskDispatchWorkResponse work, AssistantOperationRequest operation,
        CancellationToken cancellationToken)
    {
        var submitted = await assistant.SubmitAsync(operation, cancellationToken);
        if (submitted.IsSuccess) return new HelpdeskClassificationResponse(work, HelpdeskDispatchOutcome.Waiting);

        // Its quota, a 409 or not available: the ticket does not wait for an engine that did not take the request.
        SubmissionRefused(logger, work.RequestId, submitted.Error.Code);
        return await UnclassifiedAsync(work, HelpdeskUnclassifiedReason.AssistantFailed, cancellationToken);
    }

    private async Task<HelpdeskClassificationResponse> AwaitAsync(HelpdeskDispatchWorkResponse work, CancellationToken cancellationToken)
    {
        // Requesting it saved what the operation is built from; if the options alone no longer fit what the assistant reads, it is not asked.
        if (work.ClassificationOperation is not { } operation)
        {
            return await UnclassifiedAsync(work, HelpdeskUnclassifiedReason.OptionsTooLong, cancellationToken);
        }

        // Read first: a proposal that came in time classifies the ticket even if the worker looks late, while its content lasts. The
        // ticket waits a minute at most since it was asked (JT52).
        var timedOut = timeProvider.GetUtcNow().UtcDateTime >= operation.OccurredAtUtc + HelpdeskClassificationRequestPolicy.Wait;
        var found = await assistant.GetAsync(operation.Context, operation.RequestId, cancellationToken);
        if (found.IsFailure)
        {
            if (found.Error.Type != ErrorType.NotFound)
            {
                OperationNotRead(logger, work.RequestId, found.Error.Code);
                return await UnclassifiedAsync(work, HelpdeskUnclassifiedReason.AssistantFailed, cancellationToken);
            }

            // The engine never took it (the host stopped before asking): within the minute it is asked again with the same id.
            return timedOut ? await TimedOutAsync(work, operation, cancellationToken) : await SubmitAsync(work, operation, cancellationToken);
        }

        return found.Value.State switch
        {
            "pending" or "running" when timedOut => await TimedOutAsync(work, operation, cancellationToken),
            "pending" or "running" => new HelpdeskClassificationResponse(work, HelpdeskDispatchOutcome.Waiting),
            "completed" => await ClassifiedAsync(work, ProposalOf(found.Value), cancellationToken),

            // Failed, expired, canceled or uncertain: the assistant could not classify it.
            _ => await UnclassifiedAsync(work, HelpdeskUnclassifiedReason.AssistantFailed, cancellationToken),
        };
    }

    // Past the minute, still running or never taken: the operation is canceled, whatever it was doing, and not asked again.
    private async Task<HelpdeskClassificationResponse> TimedOutAsync(HelpdeskDispatchWorkResponse work, AssistantOperationRequest operation,
        CancellationToken cancellationToken)
    {
        var canceled = await assistant.CancelAsync(operation.Context, operation.RequestId, cancellationToken);
        if (canceled.IsFailure) CancelFailed(logger, work.RequestId, canceled.Error.Code);
        return await UnclassifiedAsync(work, HelpdeskUnclassifiedReason.TimedOut, cancellationToken);
    }

    private async Task<HelpdeskClassificationResponse> ClassifiedAsync(HelpdeskDispatchWorkResponse work,
        HelpdeskClassificationProposalPayload? proposal, CancellationToken cancellationToken)
    {
        var classified = await steps.ClassifyAsync(work, proposal, cancellationToken);
        if (classified.IsFailure) return NotSaved(work, classified.Error);
        if (classified.Value.Classification is HelpdeskTicketClassification.Unclassified { Reason: var reason }) Unclassified(logger, work.RequestId, reason);
        else Classified(logger, work.RequestId);
        return Ready(work, classified.Value);
    }

    private async Task<HelpdeskClassificationResponse> UnclassifiedAsync(HelpdeskDispatchWorkResponse work, HelpdeskUnclassifiedReason reason,
        CancellationToken cancellationToken)
    {
        var unclassified = await steps.MarkUnclassifiedAsync(work, reason, cancellationToken);
        if (unclassified.IsFailure) return NotSaved(work, unclassified.Error);
        Unclassified(logger, work.RequestId, reason);
        return Ready(work, unclassified.Value);
    }

    // The ticket is created with what the step saved: the classification goes in its draft.
    private static HelpdeskClassificationResponse Ready(HelpdeskDispatchWorkResponse work, HelpdeskClassificationStepResponse saved) =>
        new(work with
        {
            Draft = work.Draft with
            {
                Classification = saved.Classification ?? throw new InvalidOperationException("The step did not decide the classification."),
            },
        });

    // A reservation that is no longer ours, or a rule that refused it: the attempt ends as failed (the confirmation refuses it
    // without the reservation), and the next one reads the request again.
    private HelpdeskClassificationResponse NotSaved(HelpdeskDispatchWorkResponse work, Error error)
    {
        ClassificationNotSaved(logger, work.RequestId, error.Code);
        return new HelpdeskClassificationResponse(work, HelpdeskDispatchOutcome.Failed);
    }

    // The proposal of helpdesk.classify@1 the operation closed on; null if it closed on anything else.
    private static HelpdeskClassificationProposalPayload? ProposalOf(AssistantOperationResponse operation) =>
        (operation.Proposals.FirstOrDefault(IsClassification) ?? (operation.Proposal is { } proposal && IsClassification(proposal) ? proposal : null))
            ?.Payload as HelpdeskClassificationProposalPayload;

    private static bool IsClassification(AssistantObservedProposal proposal) =>
        proposal.Capability == HelpdeskClassificationAssistantCapabilitySource.Reference && proposal.Payload is HelpdeskClassificationProposalPayload;

    [LoggerMessage(Level = LogLevel.Information, Message = "Helpdesk request {RequestId} was classified by the assistant")]
    private static partial void Classified(ILogger logger, Guid requestId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Helpdesk request {RequestId} goes out unclassified: {Reason}")]
    private static partial void Unclassified(ILogger logger, Guid requestId, HelpdeskUnclassifiedReason reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The Jira options to classify helpdesk request {RequestId} could not be read; the attempt counts as failed")]
    private static partial void OptionsNotListed(ILogger logger, Guid requestId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jira refused the options to classify helpdesk request {RequestId} (status {StatusCode}, none if unreadable); it goes out unclassified")]
    private static partial void OptionsRefused(ILogger logger, Guid requestId, int? statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The Jira options to classify helpdesk request {RequestId} do not fit what the assistant reads: {Components} components and {Priorities} priorities need {Characters} characters without the description, over the {MaxCharacters} it reads; it goes out unclassified")]
    private static partial void OptionsTooLong(ILogger logger, Guid requestId, int components, int priorities, int characters, int maxCharacters);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The assistant did not take the classification of helpdesk request {RequestId}: {ErrorCode}")]
    private static partial void SubmissionRefused(ILogger logger, Guid requestId, string errorCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The classification of helpdesk request {RequestId} could not be read: {ErrorCode}")]
    private static partial void OperationNotRead(ILogger logger, Guid requestId, string errorCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The classification of helpdesk request {RequestId} could not be canceled: {ErrorCode}")]
    private static partial void CancelFailed(ILogger logger, Guid requestId, string errorCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The classification of helpdesk request {RequestId} was not saved: {ErrorCode}; the attempt counts as failed")]
    private static partial void ClassificationNotSaved(ILogger logger, Guid requestId, string errorCode);
}
