using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers;

/// <summary>
/// DOC6 después de publicar (ADR 0039, MW4, H12): cada vuelta aplica las extracciones terminadas, reserva los pedidos cuyo formulario tiene
/// una versión publicada con lectura activa y documentos pendientes, pide la extracción de cada uno y registra su resultado, cada paso en su
/// propio scope. Las excepciones consecutivas por documento se persisten en la fila hasta <see cref="MaxThrows"/> veces seguidas, sin estado en
/// memoria, para que un documento roto salga con <c>ExtractionUnavailable</c> sin trabar el resto de la propuesta ni los pedidos de la persona.
/// </summary>
internal sealed partial class FormDocumentRereadProcessor(
    IServiceScopeFactory scopes,
    ILogger<FormDocumentRereadProcessor> logger)
    : IFormDocumentRereadProcessor
{
    public const int MaxThrows = 3;

    public async Task<FormDocumentRereadRoundOutcome> ProcessDueAsync(CancellationToken cancellationToken)
    {
        var progressed = false;
        var retrySoon = false;
        FormDocumentRereadDueResponse due;
        await using (var scope = scopes.CreateAsyncScope())
        {
            due = await scope.ServiceProvider.GetRequiredService<IFormDocumentRereadService>().ListDueAsync(cancellationToken);
        }

        var rereadingBatch = due.DocumentIds;
        var seenUnclosedIds = new HashSet<Guid>();
        while (rereadingBatch.Count > 0 && !cancellationToken.IsCancellationRequested)
        {
            foreach (var documentId in rereadingBatch)
            {
                var stepRan = false;
                var closed = false;
                await StepAsync(async services =>
                {
                    var applied = await services.GetRequiredService<IFormReceivedDocumentExtractionService>().ApplyAsync(documentId, cancellationToken);
                    stepRan = true;
                    if (applied.IsSuccess)
                    {
                        if (applied.Value.State != "pending")
                        {
                            progressed = true;
                            closed = true;
                        }
                    }
                    else if (applied.Error == FormDefinitionErrors.Forbidden
                        || applied.Error == FormReceivedDocumentErrors.NotFound
                        || applied.Error == FormReceivedDocumentErrors.ExtractionNotFound)
                    {
                        closed = true;
                        if (applied.Error == FormDefinitionErrors.Forbidden)
                        {
                            progressed = true;
                        }
                    }
                    else
                    {
                        retrySoon = true;
                    }

                    return applied;
                }, cancellationToken);

                if (!stepRan)
                {
                    retrySoon = true;
                }

                if (!closed)
                {
                    seenUnclosedIds.Add(documentId);
                }
            }

            if (rereadingBatch.Count < IFormDocumentRereadService.BatchSize
                || cancellationToken.IsCancellationRequested)
            {
                break;
            }

            await using var nextScope = scopes.CreateAsyncScope();
            rereadingBatch = await nextScope.ServiceProvider.GetRequiredService<IFormDocumentRereadService>()
                .ListRereadingDocumentsAsync(seenUnclosedIds, cancellationToken);
        }

        foreach (var proposalId in due.ProposalIds)
        {
            FormDocumentRereadWorkResponse? work = null;
            await StepAsync(async services =>
            {
                var reserved = await services.GetRequiredService<IFormDocumentRereadService>().ReserveAsync(proposalId, cancellationToken);
                work = reserved.IsSuccess ? reserved.Value : null;
                return reserved;
            }, cancellationToken, proposalId);
            if (work is null)
            {
                continue;
            }

            progressed = true;

            foreach (var documentId in work.DocumentIds)
            {
                var priorThrows = work.PriorThrows?.GetValueOrDefault(documentId) ?? 0;
                Result? read = null;
                if (priorThrows < MaxThrows)
                {
                    await StepAsync(async services =>
                    {
                        read = await services.GetRequiredService<IFormReceivedDocumentExtractionService>()
                            .RereadAsync(new(documentId, work.DefinitionId, work.ActorUserId, work.Culture, work.TimeZoneId), cancellationToken);
                        return read;
                    }, cancellationToken, work.ProposalId);
                    if (read is null)
                    {
                        var consecutiveThrows = await PersistThrowAsync(work.ProposalId, work.VersionId, documentId, priorThrows, cancellationToken);
                        if (consecutiveThrows < MaxThrows)
                        {
                            continue;
                        }
                    }
                }

                if (read is null)
                {
                    read = FormReceivedDocumentErrors.ExtractionUnavailable;
                    LogLeftOut(logger, MaxThrows, read.Error.Code);
                }
                else if (read.IsFailure)
                {
                    LogNotRead(logger, read.Error.Code);
                }

                var goOn = true;
                var recorded = false;
                await StepAsync(async services =>
                {
                    var outcome = await services.GetRequiredService<IFormDocumentRereadService>()
                        .RecordAsync(new(work.ProposalId, work.VersionId, documentId, read.IsFailure ? read.Error : null), cancellationToken);
                    recorded = true;
                    goOn = outcome.IsFailure || outcome.Value;
                    return outcome;
                }, cancellationToken, work.ProposalId);
                if (!recorded)
                {
                    await PersistThrowAsync(work.ProposalId, work.VersionId, documentId, priorThrows, cancellationToken);
                }

                if (!goOn)
                {
                    break;
                }
            }
        }

        return new(progressed, retrySoon);
    }

    private async Task<int> PersistThrowAsync(
        Guid proposalId,
        Guid versionId,
        Guid documentId,
        int priorThrows,
        CancellationToken cancellationToken)
    {
        var updated = priorThrows + 1;
        await StepAsync(async services =>
        {
            var persisted = await services.GetRequiredService<IFormDocumentRereadService>()
                .RecordThrowAsync(proposalId, versionId, documentId, cancellationToken);
            if (persisted.IsSuccess && persisted.Value > 0)
            {
                updated = persisted.Value;
            }

            return persisted;
        }, cancellationToken, proposalId);
        return updated;
    }

    private async Task StepAsync<T>(Func<IServiceProvider, Task<T>> step, CancellationToken cancellationToken, Guid? proposalId = null)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await step(scope.ServiceProvider);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogFailed(logger, proposalId, exception.GetType().Name);
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "A step of reading again the documents of proposal {ProposalId} failed with {ExceptionType}; a later round tries again.")]
    private static partial void LogFailed(ILogger logger, Guid? proposalId, string exceptionType);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "A document of a form built from documents was not read again: {ErrorCode}.")]
    private static partial void LogNotRead(ILogger logger, string errorCode);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "A document of a form built from documents left the ones to read again after {Throws} steps in a row threw: {ErrorCode}.")]
    private static partial void LogLeftOut(ILogger logger, int throws, string errorCode);
}
