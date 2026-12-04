using System.Diagnostics;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

/// <summary>
/// Procesa los mensajes que guardó el webhook (sección 7 del spec del ingreso con WhatsApp). Se despierta con el aviso
/// del webhook (<see cref="WhatsAppInboundSignal"/>) y además revisa la tabla cada <c>WhatsApp:InboundPollSeconds</c>,
/// así nada se pierde si la app se reinicia o si el mensaje lo recibió otra instancia. Cada contacto corre como un
/// servicio de Application, en su propia transacción: como máximo una orientación pública entre sus acciones pendientes, que
/// quedan procesados en la misma transacción. Sirve con varias instancias: el lock de cada contacto no espera, así que
/// dos instancias nunca contestan al mismo contacto a la vez. Un error con un contacto se registra y no frena a los
/// demás ni al host; sus mensajes siguen pendientes para la próxima vuelta.
/// </summary>
internal sealed partial class WhatsAppInboundProcessor(
    WhatsAppInboundSignal signal,
    IServiceScopeFactory scopeFactory,
    IOptions<WhatsAppOptions> options,
    TimeProvider timeProvider,
    ILogger<WhatsAppInboundProcessor> logger)
    : BackgroundService
{
    /// <summary>Cuántos contactos pide por consulta: después de una caída puede haber muchos esperando.</summary>
    private const int BatchSize = 50;

    /// <summary>
    /// Una vuelta: contesta a todos los contactos con mensajes pendientes, del que espera hace más al que espera hace
    /// menos. Cada contacto se intenta una sola vez por vuelta: uno que falla, o que tiene otra instancia, queda para la
    /// siguiente. La usan el ciclo en segundo plano y los tests de integración, que la llaman cuando quieren.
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
                await ProcessContactAsync(contactId, cancellationToken);
            }

            if (contactIds.Count < BatchSize)
            {
                return;
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;

        // Apagado, los mensajes esperan a que alguien llame a ProcessPendingAsync: así los usan los tests.
        if (!settings.ProcessInboundInBackground)
        {
            return;
        }

        var interval = TimeSpan.FromSeconds(settings.InboundPollSeconds);
        var pendingInterval = TimeSpan.FromSeconds(Math.Min(settings.InboundPollSeconds, 2));

        // La primera vuelta es al arrancar: contesta lo que quedó pendiente de antes de un reinicio.
        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = interval;
            try
            {
                await ProcessPendingAsync(stoppingToken);
                if (await ExistsPendingAsync(stoppingToken)) wait = pendingInterval;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // Por ejemplo, la base no respondió. Un error que saliera de acá apagaría el host entero: se registra y
                // la próxima vuelta lo intenta de nuevo.
                LogRoundFailed(logger, exception);
            }

            await signal.WaitAsync(wait, timeProvider, stoppingToken);
        }
    }

    private async Task<bool> ExistsPendingAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        return await scope.ServiceProvider.GetRequiredService<IWhatsAppAssistantReader>()
            .ExistsPendingAsync(nowUtc, cancellationToken)
            || await scope.ServiceProvider.GetRequiredService<IWhatsAppAudioReader>()
                .ExistsPendingAsync(nowUtc, cancellationToken)
            || await scope.ServiceProvider.GetRequiredService<IWhatsAppSpreadsheetReader>()
                .ExistsPendingAsync(nowUtc, cancellationToken)
            || await scope.ServiceProvider.GetRequiredService<IWhatsAppReceivedDocumentReader>()
                .ExistsPendingAsync(nowUtc, cancellationToken);
    }

    private async Task<IReadOnlyList<Guid>> ListPendingContactsAsync(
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
        return inbound.Concat(audio).Concat(spreadsheets).Concat(documents).Concat(pending).Concat(replies).Concat(locations).Distinct().Take(BatchSize).ToArray();
    }

    /// <summary>
    /// Un scope por contacto: su propio contexto y su propia conexión. IWhatsAppInboundService abre ahí su límite
    /// (ExecuteInTransactionAsync) y, si algo falla, lo deshace y suelta los locks antes de que este catch registre el
    /// error. Así un contacto con un problema no deja a medio guardar nada de otro, y sus mensajes quedan pendientes para
    /// la vuelta siguiente.
    /// </summary>
    private async Task ProcessContactAsync(Guid contactId, CancellationToken cancellationToken)
    {
        // H19: the round continues the trace of the last message of the chat.
        using var activity = WhatsAppTelemetry.StartInbound(await FindTraceAsync(contactId, cancellationToken));
        try
        {
            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                var service = scope.ServiceProvider.GetRequiredService<IWhatsAppInboundService>();
                var processed = await service.ProcessContactAsync(contactId, cancellationToken);
                if (processed.IsFailure || !processed.Value) return;
            }
            await ProcessActionRepliesAsync(contactId, cancellationToken);
            await ProcessFlowLocationsAsync(contactId, cancellationToken);
            await ProcessAuthoringTapAsync(contactId, cancellationToken);
            await ProcessDocumentTapAsync(contactId, cancellationToken);
            await ProcessSupportTapAsync(contactId, cancellationToken);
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
            if (work is not null) await ProcessAssistantAsync(contactId, work, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            LogContactFailed(logger, contactId, exception);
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
    private async Task ProcessActionRepliesAsync(Guid contactId, CancellationToken cancellationToken)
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
            return;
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
                return;
            }
        }
    }

    // W1-A: a location, or a tap on «Seguir sin ubicación», resolves the send that waits for it and lets its Flow go out. Its own
    // failure is logged and retried in the next round, which finds the answer still unresolved.
    private async Task ProcessFlowLocationsAsync(Guid contactId, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IWhatsAppFlowLocationService>().ProcessAsync(contactId, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogFlowLocationsFailed(logger, contactId, exception);
        }
    }

    // IA3-A: a tap on an authoring summary's button is answered with fixed texts and, for «Crear», what its owner created.
    private async Task ProcessAuthoringTapAsync(Guid contactId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IWhatsAppAssistantAuthoringService>().ProcessTapAsync(contactId, cancellationToken);
    }

    // Task 9 of the documents: a tap on an option of a document question is answered before interpreting; a form chosen when the document
    // was not recognized leaves the reference the interpretation below takes.
    private async Task ProcessDocumentTapAsync(Guid contactId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IWhatsAppAssistantDocumentService>().ProcessTapAsync(contactId, cancellationToken);
    }

    private async Task ProcessSupportTapAsync(Guid contactId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IWhatsAppAssistantSupportService>().ProcessTapAsync(contactId, cancellationToken);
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
        var outcome = await RunOperationAsync(work, cancellationToken, recoverExisting: true);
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
        var outcome = await RunOperationAsync(work, cancellationToken, recoverExisting: true);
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
        var outcome = await RunOperationAsync(work, cancellationToken, recoverExisting: work.RecoverOnly);
        await using var completeScope = scopeFactory.CreateAsyncScope();
        var completed = await completeScope.ServiceProvider.GetRequiredService<IWhatsAppAudioDispatchService>()
            .CompleteAsync(contactId, work.RequestId, outcome, cancellationToken);
        return completed.IsSuccess && outcome.IsSuccess && outcome.Value.State == "completed" && outcome.Value.NormalizedAudio is not null;
    }

    private async Task<Result<AssistantOperationResponse>> RunOperationAsync(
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

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "A round of the WhatsApp inbound processor failed; the pending messages are retried in the next round")]
    private static partial void LogRoundFailed(ILogger logger, Exception exception);
}
