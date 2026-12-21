using System.Collections.Concurrent;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

/// <summary>
/// AB-437: «escribiendo…» on the person's message while the assistant prepares the answer. The dispatch decides when (a turn that starts
/// now and that the saved agent answers) and the inbound round shows it as it submits the turn. Meta keeps the dots until the answer
/// arrives or 25 s go by: a turn that still waits for the engine at <see cref="RenewAfter"/> shows them once more, after reading its
/// reference once, in memory and without polling. Losing it only costs the dots (ADR 0018): no queue and no retries, and a failure is
/// logged without the wamid or the number and never holds the answer back.
/// </summary>
internal sealed partial class WhatsAppTypingIndicator : IDisposable
{
    /// <summary>When the dots are shown again, before the 25 s Meta keeps them.</summary>
    internal static readonly TimeSpan RenewAfter = TimeSpan.FromSeconds(20);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<WhatsAppTypingIndicator> _logger;
    private readonly CancellationTokenSource _stopping = new();
    // Taken once: after Dispose the token still says it was cancelled, while the source would throw.
    private readonly CancellationToken _stoppingToken;
    private readonly ConcurrentDictionary<Guid, Task> _renewals = new();

    public WhatsAppTypingIndicator(IServiceScopeFactory scopeFactory, TimeProvider timeProvider, ILogger<WhatsAppTypingIndicator> logger)
    {
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;
        _logger = logger;
        _stoppingToken = _stopping.Token;
    }

    /// <summary>Shows the dots now and, if Meta took them, schedules their only renewal. It never throws.</summary>
    public async Task ShowAsync(Guid contactId, Guid requestId, string waMessageId, CancellationToken cancellationToken)
    {
        if (!await SendAsync(contactId, waMessageId, cancellationToken) || _stoppingToken.IsCancellationRequested) return;

        var renewal = RenewAsync(contactId, requestId, waMessageId, _stoppingToken);
        _renewals[requestId] = renewal;
        if (renewal.IsCompleted) _renewals.TryRemove(new KeyValuePair<Guid, Task>(requestId, renewal));
    }

    /// <summary>The renewal that waits for a turn, or a completed task: the tests await it after moving the clock.</summary>
    internal Task RenewalAsync(Guid requestId) => _renewals.TryGetValue(requestId, out var renewal) ? renewal : Task.CompletedTask;

    public void Dispose()
    {
        _stopping.Cancel();
        _stopping.Dispose();
    }

    private async Task RenewAsync(Guid contactId, Guid requestId, string waMessageId, CancellationToken stopping)
    {
        try
        {
            await Task.Delay(RenewAfter, _timeProvider, stopping);
            if (await StillWaitingAsync(contactId, requestId, stopping)) await SendAsync(contactId, waMessageId, stopping);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // The app stops: the dots go away on their own.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            LogFailed(_logger, contactId, exception);
        }
        finally
        {
            _renewals.TryRemove(requestId, out _);
        }
    }

    // Only a turn still waiting for the engine: an answer, a «No responder» or a newer message already closed its reference.
    private async Task<bool> StillWaitingAsync(Guid contactId, Guid requestId, CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var reference = await scope.ServiceProvider.GetRequiredService<IWhatsAppAssistantReader>().FindAsync(contactId, requestId, cancellationToken);
        return reference?.State == WhatsAppAssistantRequestState.Pending;
    }

    private async Task<bool> SendAsync(Guid contactId, string waMessageId, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<IWhatsAppTypingClient>().ShowAsync(waMessageId, cancellationToken);
            if (!result.Shown) LogNotShown(_logger, contactId, result.MetaErrorCode);
            return result.Shown;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            LogFailed(_logger, contactId, exception);
            return false;
        }
    }

    // The contact's id is ours: it says nothing of the person. Never the wamid nor the number.
    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Meta did not show the typing indicator to the WhatsApp contact {ContactId} (Meta error {MetaErrorCode}); the answer goes on without it")]
    private static partial void LogNotShown(ILogger logger, Guid contactId, int? metaErrorCode);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The typing indicator for the WhatsApp contact {ContactId} failed; the answer goes on without it")]
    private static partial void LogFailed(ILogger logger, Guid contactId, Exception exception);
}
