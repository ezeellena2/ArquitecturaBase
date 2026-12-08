using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

internal sealed class FormDocumentRereadRoundService(
    IFormDocumentRereadProcessor processor,
    IFormDocumentProposalReader reader,
    TimeProvider timeProvider)
    : IFormDocumentRereadRoundService
{
    private static readonly TimeSpan FallbackRetryDelay = TimeSpan.FromSeconds(30);

    public async Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken)
    {
        bool progressed;
        DateTime nowUtc;
        DateTime? nextDue;
        try
        {
            progressed = await processor.ProcessDueAsync(cancellationToken);
            nowUtc = timeProvider.GetUtcNow().UtcDateTime;
            nextDue = await reader.FindNextRereadAtAsync(nowUtc, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new InvalidOperationException($"Form document reread round failed ({exception.GetType().Name}).");
        }

        if (nextDue is not { } due)
        {
            return null;
        }

        var wait = due - nowUtc;
        return wait <= TimeSpan.Zero ? (progressed ? TimeSpan.Zero : FallbackRetryDelay) : wait;
    }
}
