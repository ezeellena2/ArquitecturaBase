using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

/// <summary>
/// Envía a Jira los pedidos y las respuestas de soporte en rondas invocadas por Wolverine o por los tests (ADR 0036, ADR 0039, MW5).
/// Cada pedido o respuesta pasa por sus pasos en scopes separados: reserva, clasificación con IA (fase 5), efecto y confirmación. Si llegó
/// el aviso de clasificación terminada de un pedido, lo atiende primero sin esperar el reloj de respaldo.
/// </summary>
internal sealed partial class HelpdeskDispatchProcessor(
    IServiceScopeFactory scopes,
    ILogger<HelpdeskDispatchProcessor> logger) : IHelpdeskDispatchProcessor
{
    public async Task DispatchClassifiedAsync(Guid requestId, CancellationToken cancellationToken)
    {
        try
        {
            await DispatchAsync(requestId, classificationCompleted: true, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogRequestFailed(logger, requestId, exception.GetType().Name);
        }
    }

    public async Task ProcessDueAsync(CancellationToken cancellationToken)
    {
        await ProcessRoundAsync(
            provider => provider.GetRequiredService<IHelpdeskDispatchService>().ListDueIdsAsync(cancellationToken),
            (requestId, ct) => DispatchAsync(requestId, classificationCompleted: false, ct),
            cancellationToken);
        await ProcessRoundAsync(
            provider => provider.GetRequiredService<IHelpdeskReplyDispatchService>().ListDueIdsAsync(cancellationToken),
            DispatchReplyAsync,
            cancellationToken);
    }

    private async Task ProcessRoundAsync(
        Func<IServiceProvider, Task<IReadOnlyList<Guid>>> listDue,
        Func<Guid, CancellationToken, Task> dispatch,
        CancellationToken cancellationToken)
    {
        var attempted = new HashSet<Guid>();
        while (true)
        {
            IReadOnlyList<Guid> due;
            await using (var listing = scopes.CreateAsyncScope())
            {
                due = await listDue(listing.ServiceProvider);
            }

            var pending = due.Where(attempted.Add).ToArray();
            if (pending.Length == 0) return;
            foreach (var requestId in pending)
            {
                try
                {
                    await dispatch(requestId, cancellationToken);
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    LogRequestFailed(logger, requestId, exception.GetType().Name);
                }
            }
        }
    }

    private async Task DispatchAsync(Guid requestId, bool classificationCompleted, CancellationToken cancellationToken)
    {
        var outcome = await DispatchOnceAsync(requestId, classificationCompleted, cancellationToken);
        if (outcome == HelpdeskDispatchOutcome.ClassificationRejected)
        {
            await DispatchOnceAsync(requestId, classificationCompleted: false, cancellationToken);
        }
    }

    private async Task<HelpdeskDispatchOutcome?> DispatchOnceAsync(Guid requestId, bool classificationCompleted, CancellationToken cancellationToken)
    {
        HelpdeskDispatchWorkResponse? work;
        await using (var reservation = scopes.CreateAsyncScope())
        {
            work = await reservation.ServiceProvider.GetRequiredService<IHelpdeskDispatchService>()
                .ReserveAsync(requestId, classificationCompleted, cancellationToken);
        }

        if (work is null) return null;

        HelpdeskClassificationResponse classified;
        try
        {
            await using var classification = scopes.CreateAsyncScope();
            classified = await classification.ServiceProvider.GetRequiredService<IHelpdeskClassificationService>()
                .ClassifyAsync(work, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogClassificationFailed(logger, requestId, exception.GetType().Name);
            classified = new HelpdeskClassificationResponse(work, HelpdeskDispatchOutcome.Failed);
        }

        HelpdeskSendResponse sent;
        if (classified.Ended is { } ended)
        {
            sent = new HelpdeskSendResponse(ended);
        }
        else
        {
            await using var effect = scopes.CreateAsyncScope();
            sent = await effect.ServiceProvider.GetRequiredService<IHelpdeskDispatchService>().SendAsync(classified.Work, cancellationToken);
        }

        await using var completion = scopes.CreateAsyncScope();
        await completion.ServiceProvider.GetRequiredService<IHelpdeskDispatchService>().CompleteAsync(work, sent, cancellationToken);
        return sent.Outcome;
    }

    private async Task DispatchReplyAsync(Guid replyId, CancellationToken cancellationToken)
    {
        HelpdeskReplyWorkResponse? work;
        await using (var reservation = scopes.CreateAsyncScope())
        {
            work = await reservation.ServiceProvider.GetRequiredService<IHelpdeskReplyDispatchService>().ReserveAsync(replyId, cancellationToken);
        }

        if (work is null) return;

        HelpdeskReplySendResponse sent;
        await using (var effect = scopes.CreateAsyncScope())
        {
            sent = await effect.ServiceProvider.GetRequiredService<IHelpdeskReplyDispatchService>().SendAsync(work, cancellationToken);
        }

        await using var completion = scopes.CreateAsyncScope();
        await completion.ServiceProvider.GetRequiredService<IHelpdeskReplyDispatchService>().CompleteAsync(work, sent, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Helpdesk request or reply {RequestId} failed with {ExceptionType}; its reservation expires and it is retried.")]
    private static partial void LogRequestFailed(ILogger logger, Guid requestId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The classification of helpdesk request {RequestId} failed with {ExceptionType}; the attempt counts as failed.")]
    private static partial void LogClassificationFailed(ILogger logger, Guid requestId, string exceptionType);
}
