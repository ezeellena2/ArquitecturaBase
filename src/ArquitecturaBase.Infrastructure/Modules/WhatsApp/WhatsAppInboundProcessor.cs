using System.Diagnostics;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

/// <summary>
/// Corre los pasos de la entrada de un contacto (sección 7 del spec del ingreso con WhatsApp). Lo llama la vuelta del contacto
/// (<c>WhatsAppInboundRoundService</c>), que corre el handler de su aviso de RabbitMQ (ADR 0050) y decide cuándo vuelve. Cada paso
/// corre como un servicio de Application, en su propio scope y su propia transacción: como máximo una orientación pública entre sus
/// acciones pendientes, que quedan procesados en la misma transacción. El lock del contacto no espera: si otro lo tiene, no corre
/// nada. Un error en un paso se registra y no frena a los demás; lo que quedó pendiente se mira de nuevo más tarde.
/// </summary>
internal sealed partial class WhatsAppInboundProcessor(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<WhatsAppInboundProcessor> logger,
    WhatsAppTypingIndicator typing)
    : IWhatsAppInboundProcessor
{
    /// <summary>Cuántos contactos pide por consulta: después de una caída puede haber muchos esperando.</summary>
    internal const int BatchSize = 50;

    /// <summary>
    /// Una vuelta de todos los contactos con algo pendiente, del que espera hace más al que espera hace menos, cada uno una sola
    /// vez: uno que falla, o que tiene otro, queda para la siguiente. La usan los tests de integración, que avanzan la entrada a
    /// mano con el handler apagado.
    /// </summary>
    public async Task ProcessPendingAsync(CancellationToken cancellationToken = default)
    {
        var attempted = new HashSet<Guid>();

        while (true)
        {
            var contactIds = await ListPendingContactsAsync(attempted, cancellationToken);

            foreach (var contactId in contactIds)
            {
                attempted.Add(contactId);
                await RunContactAsync(contactId, cancellationToken);
            }

            if (contactIds.Count < BatchSize)
            {
                return;
            }
        }
    }

    /// <summary>Los contactos con algo pendiente ahora, de a <see cref="BatchSize"/>, sin los ya vistos: también al arrancar (ADR 0039).</summary>
    internal async Task<IReadOnlyList<Guid>> ListPendingContactsAsync(
        IReadOnlyCollection<Guid> attempted,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();

        var inbound = await scope.ServiceProvider.GetRequiredService<IWhatsAppMessageRepository>()
            .ListContactsWithPendingInboundAsync(attempted, BatchSize, cancellationToken);
        var pending = await scope.ServiceProvider.GetRequiredService<IWhatsAppAssistantReader>()
            .ListPendingContactsAsync(attempted, BatchSize, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        var audio = await scope.ServiceProvider.GetRequiredService<IWhatsAppAudioReader>()
            .ListPendingContactsAsync(attempted, BatchSize, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        var spreadsheets = await scope.ServiceProvider.GetRequiredService<IWhatsAppSpreadsheetReader>()
            .ListPendingContactsAsync(attempted, BatchSize, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        var documents = await scope.ServiceProvider.GetRequiredService<IWhatsAppReceivedDocumentReader>()
            .ListPendingContactsAsync(attempted, BatchSize, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        var replies = await scope.ServiceProvider.GetRequiredService<IWhatsAppFormActionReader>()
            .ListContactsWithPendingRepliesAsync(attempted, BatchSize, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        var locations = await scope.ServiceProvider.GetRequiredService<IWhatsAppFlowSessionReader>()
            .ListContactsWithPendingLocationsAsync(attempted, BatchSize, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        // AB-338: a load left «confirmando» repeats its capture after a restart, even if nothing else is pending.
        var loads = await scope.ServiceProvider.GetRequiredService<IWhatsAppConversationalLoadReader>()
            .ListConfirmingContactsAsync(attempted, BatchSize, cancellationToken);
        return inbound.Concat(audio).Concat(spreadsheets).Concat(documents).Concat(pending).Concat(replies).Concat(locations).Concat(loads)
            .Distinct().Take(BatchSize).ToArray();
    }

    /// <summary>
    /// Un scope por paso: su propio contexto y su propia conexión. IWhatsAppInboundService abre ahí su límite
    /// (ExecuteInTransactionAsync) y, si algo falla, lo deshace y suelta los locks antes de que este catch registre el
    /// error. Así un paso con un problema no deja a medio guardar nada de otro, y lo pendiente queda para la vuelta siguiente.
    /// </summary>
    public async Task<WhatsAppInboundRoundOutcome> RunContactAsync(Guid contactId, CancellationToken cancellationToken)
    {
        // H19: the round continues the trace of the last message of the chat.
        using var activity = WhatsAppTelemetry.StartInbound(await FindTraceAsync(contactId, cancellationToken));
        try
        {
            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                var service = scope.ServiceProvider.GetRequiredService<IWhatsAppInboundService>();
                var processed = await service.ProcessContactAsync(contactId, cancellationToken);
                if (processed.IsFailure) return WhatsAppInboundRoundOutcome.Failed;
                if (!processed.Value)
                {
                    var messages = scope.ServiceProvider.GetRequiredService<IWhatsAppMessageReader>();
                    return await messages.ExistsContactAsync(contactId, cancellationToken)
                        ? WhatsAppInboundRoundOutcome.Skipped
                        : WhatsAppInboundRoundOutcome.Done;
                }
            }
            var replied = await ProcessActionRepliesAsync(contactId, cancellationToken);
            var located = await ProcessFlowLocationsAsync(contactId, cancellationToken);
            await ProcessCreationTapsAsync(contactId, cancellationToken);
            await ProcessDocumentTapAsync(contactId, cancellationToken);
            // A received spreadsheet is downloaded, prepared and copied before the interpretation: it is a source, or its contiguous
            // text's pair, only once it is stored.
            await PrepareSpreadsheetAsync(contactId, cancellationToken);
            // A received document is downloaded, prepared and copied before the interpretation too, and read when it will be used,
            // polled like an audio's normalization.
            await ProcessDocumentAsync(contactId, cancellationToken);
            // Retire an interpretation superseded by a new audio before attempting its normalization.
            var work = await PrepareAssistantAsync(contactId, cancellationToken);
            var completedAudio = await ProcessAudioAsync(contactId, cancellationToken);
            if (work is null && completedAudio) work = await PrepareAssistantAsync(contactId, cancellationToken);
            if (work is not null)
            {
                await ProcessAssistantAsync(contactId, work, cancellationToken);
                // AB-338: a load's tap that waited for this turn is answered now.
                await ProcessCreationTapsAsync(contactId, cancellationToken);
            }
            return replied && located ? WhatsAppInboundRoundOutcome.Done : WhatsAppInboundRoundOutcome.Failed;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            LogContactFailed(logger, contactId, exception);
            return WhatsAppInboundRoundOutcome.Failed;
        }
    }

    // Only the trace: a failure to read it never holds the round back.
    private async Task<string?> FindTraceAsync(Guid contactId, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IWhatsAppMessageReader>().FindLatestInboundTraceAsync(contactId, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogTraceUnavailable(logger, contactId, exception);
            return null;
        }
    }

    // EM2-A: a tap on a form action button goes to its owner, never to the assistant. Its own failure is logged and retried in the
    // next round without holding back the rest of the contact's pipeline.
    // H21: each tap in its own scope, so its answer is queued as soon as its owners return. One that fails stops the round there and
    // the next round goes on from it: of two taps on the same notice the first decides, also when its owner failed for a moment.
    private async Task<bool> ProcessActionRepliesAsync(Guid contactId, CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> taps;
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            taps = await scope.ServiceProvider.GetRequiredService<IWhatsAppFormActionReplyService>().ListPendingAsync(contactId, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogActionRepliesFailed(logger, contactId, exception);
            return false;
        }

        foreach (var tap in taps)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IWhatsAppFormActionReplyService>().ProcessAsync(contactId, tap, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                LogActionRepliesFailed(logger, contactId, exception);
                return false;
            }
        }

        return true;
    }

    // W1-A: a location, or a tap on «Seguir sin ubicación», resolves the send that waits for it and lets its Flow go out. Its own
    // failure is logged and retried in the next round, which finds the answer still unresolved.
    private async Task<bool> ProcessFlowLocationsAsync(Guid contactId, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IWhatsAppFlowLocationService>().ProcessAsync(contactId, cancellationToken);
            return true;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogFlowLocationsFailed(logger, contactId, exception);
            return false;
        }
    }

    // IA3-A and Fase 7: a tap on an authoring summary's or a support proposal's button is answered with fixed texts and, for
    // «Crear», what its owner created. AB-350: every waiting tap is attended, each in its own scope, before what arrived after it
    // is interpreted. The reader gives a creation tap before anything that followed it, so the kinds alternate until none is left.
    // AB-338 (rule 4): a load's summary too, whose step first repeats the capture of a load found «confirmando»; a «Confirmar»
    // followed by a text saves first, and the text is interpreted after, without a load.
    private async Task ProcessCreationTapsAsync(Guid contactId, CancellationToken cancellationToken)
    {
        bool attended;
        do
        {
            var authoring = await ProcessTapAsync<IWhatsAppAssistantAuthoringService>(
                (service, token) => service.ProcessTapAsync(contactId, token), cancellationToken);
            var support = await ProcessTapAsync<IWhatsAppAssistantSupportService>(
                (service, token) => service.ProcessTapAsync(contactId, token), cancellationToken);
            var load = await ProcessTapAsync<IWhatsAppConversationalLoadService>(
                (service, token) => service.ProcessTapAsync(contactId, token), cancellationToken);
            attended = authoring || support || load;
        }
        while (attended);
    }

    private async Task<bool> ProcessTapAsync<TService>(Func<TService, CancellationToken, Task<Result<bool>>> process, CancellationToken cancellationToken)
        where TService : notnull
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var result = await process(scope.ServiceProvider.GetRequiredService<TService>(), cancellationToken);
        return result is { IsSuccess: true, Value: true };
    }

    // Task 9 of the documents: a tap on an option of a document question is answered before interpreting; a form chosen when the document
    // was not recognized leaves the reference the interpretation below takes.
    private async Task ProcessDocumentTapAsync(Guid contactId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IWhatsAppAssistantDocumentService>().ProcessTapAsync(contactId, cancellationToken);
    }

    private async Task<ArquitecturaBase.Application.Modules.WhatsApp.Models.WhatsAppAssistantWorkResponse?> PrepareAssistantAsync(Guid contactId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var prepared = await scope.ServiceProvider.GetRequiredService<IWhatsAppAssistantDispatchService>()
            .PrepareAsync(contactId, cancellationToken);
        return prepared.IsSuccess ? prepared.Value : null;
    }

    private async Task ProcessAssistantAsync(Guid contactId,
        ArquitecturaBase.Application.Modules.WhatsApp.Models.WhatsAppAssistantWorkResponse work, CancellationToken cancellationToken)
    {
        if(work.Operation is null)
        {
            await using var configuredScope=scopeFactory.CreateAsyncScope();
            await configuredScope.ServiceProvider.GetRequiredService<IWhatsAppAssistantDispatchService>()
                .CompleteConfiguredAsync(contactId,work.RequestId,cancellationToken);
            return;
        }
        // AB-437: «escribiendo…» on the person's message while the engine prepares the answer, at the same time as the submission; Meta
        // takes it off with the answer. It never throws, so a failure does not hold the answer back.
        var showing = work.TypingMessageId is { } waMessageId
            ? typing.ShowAsync(contactId, work.RequestId, waMessageId, cancellationToken)
            : Task.CompletedTask;
        var outcome = await RunOperationAsync(contactId, work, cancellationToken, recoverExisting: true);
        await showing;
        await using var completeScope = scopeFactory.CreateAsyncScope();
        await completeScope.ServiceProvider.GetRequiredService<IWhatsAppAssistantDispatchService>()
            .CompleteAsync(contactId, work.RequestId, outcome, cancellationToken);
    }

    private async Task PrepareSpreadsheetAsync(Guid contactId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IWhatsAppSpreadsheetDispatchService>().PrepareAsync(contactId, cancellationToken);
    }

    private async Task ProcessDocumentAsync(Guid contactId, CancellationToken cancellationToken)
    {
        ArquitecturaBase.Application.Modules.WhatsApp.Models.WhatsAppAssistantWorkResponse work;
        await using (var prepareScope = scopeFactory.CreateAsyncScope())
        {
            var documents = prepareScope.ServiceProvider.GetRequiredService<IWhatsAppReceivedDocumentDispatchService>();
            // Counted before it is read: a reading that never comes back is not taken for ever.
            if (await documents.TakeAsync(contactId, cancellationToken) is not { IsSuccess: true, Value: true }) return;
            try
            {
                var prepared = await documents.PrepareAsync(contactId, cancellationToken);
                if (prepared.IsFailure || prepared.Value is null) return;
                work = prepared.Value;
            }
            catch (OperationCanceledException)
            {
                // The host stopped while it was downloaded: the taking did not read anything, so its count is given back (F6).
                await GiveBackDocumentAsync(contactId);
                throw;
            }
        }
        // Get first: a reading already accepted is polled, and only one the engine does not know is submitted.
        var outcome = await RunOperationAsync(contactId, work, cancellationToken, recoverExisting: true);
        await using var completeScope = scopeFactory.CreateAsyncScope();
        await completeScope.ServiceProvider.GetRequiredService<IWhatsAppReceivedDocumentDispatchService>()
            .CompleteAsync(contactId, work.RequestId, outcome, cancellationToken);
    }

    // The token that was cancelled is not the one it is given back with.
    private async Task GiveBackDocumentAsync(Guid contactId)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IWhatsAppReceivedDocumentDispatchService>().GiveBackAsync(contactId, CancellationToken.None);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Not giving it back only leaves the count where it was.
        }
    }

    private async Task<bool> ProcessAudioAsync(Guid contactId, CancellationToken cancellationToken)
    {
        ArquitecturaBase.Application.Modules.WhatsApp.Models.WhatsAppAssistantWorkResponse? work;
        await using (var prepareScope = scopeFactory.CreateAsyncScope())
        {
            var prepared = await prepareScope.ServiceProvider.GetRequiredService<IWhatsAppAudioDispatchService>()
                .PrepareAsync(contactId, cancellationToken);
            if (prepared.IsFailure || prepared.Value is null) return false;
            work = prepared.Value;
        }
        var outcome = await RunOperationAsync(contactId, work, cancellationToken, recoverExisting: work.RecoverOnly);
        await using var completeScope = scopeFactory.CreateAsyncScope();
        var completed = await completeScope.ServiceProvider.GetRequiredService<IWhatsAppAudioDispatchService>()
            .CompleteAsync(contactId, work.RequestId, outcome, cancellationToken);
        return completed.IsSuccess && outcome.IsSuccess && outcome.Value.State == "completed" && outcome.Value.NormalizedAudio is not null;
    }

    private async Task<Result<AssistantOperationResponse>> RunOperationAsync(Guid contactId,
        ArquitecturaBase.Application.Modules.WhatsApp.Models.WhatsAppAssistantWorkResponse work, CancellationToken cancellationToken, bool recoverExisting = false)
    {
        await using var operationScope = scopeFactory.CreateAsyncScope();
        var operations = operationScope.ServiceProvider.GetRequiredService<IAssistantOperations>();
        var operation = work.Operation ?? throw new InvalidOperationException("Configured work has no model operation.");
        if (work.ShouldSubmit)
        {
            if (recoverExisting)
            {
                var existing = await operations.GetAsync(operation.Context, work.RequestId, cancellationToken);
                if (existing.IsSuccess || existing.Error.Type != ErrorType.NotFound) return existing;
                if (work.RecoverOnly) return WhatsAppAssistantErrors.StateConflict;
                if (operation.Context.AllowedCapabilities.Contains(AssistantReadProposal.Reference))
                {
                    await using var check = scopeFactory.CreateAsyncScope();
                    if (!await check.ServiceProvider.GetRequiredService<IWhatsAppAssistantQueryService>()
                        .CanSubmitAsync(contactId, work.RequestId, cancellationToken))
                        return WhatsAppAssistantErrors.StateConflict;
                }
            }
            var accepted = await operations.SubmitAsync(operation, cancellationToken);
            if (accepted.IsFailure) return Result.Failure<AssistantOperationResponse>(accepted.Error);
        }
        return await operations.GetAsync(operation.Context, work.RequestId, cancellationToken);
    }

    // El id del contacto es nuestro: no dice nada de la persona, y sirve para encontrarlo en la base.
    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The WhatsApp inbound processor could not read the trace of the contact {ContactId}; its round goes on without it")]
    private static partial void LogTraceUnavailable(ILogger logger, Guid contactId, Exception exception);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "The WhatsApp inbound processor could not process the contact {ContactId}; its messages stay pending for the next round")]
    private static partial void LogContactFailed(ILogger logger, Guid contactId, Exception exception);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "The WhatsApp inbound processor could not hand over the form action replies of the contact {ContactId}; they are retried in the next round")]
    private static partial void LogActionRepliesFailed(ILogger logger, Guid contactId, Exception exception);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "The WhatsApp inbound processor could not resolve the locations of the contact {ContactId}; they are retried in the next round")]
    private static partial void LogFlowLocationsFailed(ILogger logger, Guid contactId, Exception exception);
}
