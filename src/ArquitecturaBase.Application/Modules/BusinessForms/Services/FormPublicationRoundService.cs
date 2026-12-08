using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

internal sealed class FormPublicationRoundService(
    IFormPublicationProcessor processor,
    IFormPublicationReader reader,
    TimeProvider timeProvider)
    : IFormPublicationRoundService
{
    private static readonly TimeSpan FallbackRetryDelay = TimeSpan.FromSeconds(30);

    public async Task<TimeSpan?> ProcessNextAsync(Guid? readyOperationId, CancellationToken cancellationToken)
    {
        bool progressed;
        DateTime? nextDue;
        try
        {
            progressed = await processor.ProcessNextAsync(readyOperationId, cancellationToken, channelSignaled: readyOperationId.HasValue);
            nextDue = await reader.FindNextCheckAtAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new InvalidOperationException($"Form publication round failed ({exception.GetType().Name}).");
        }

        if (nextDue is not { } due)
        {
            return null;
        }

        var wait = due - timeProvider.GetUtcNow().UtcDateTime;
        return wait <= TimeSpan.Zero ? (progressed ? TimeSpan.Zero : FallbackRetryDelay) : wait;
    }
}
