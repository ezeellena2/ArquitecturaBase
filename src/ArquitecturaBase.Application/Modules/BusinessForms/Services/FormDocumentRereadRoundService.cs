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
        var outcome = await processor.ProcessDueAsync(cancellationToken);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var nextDue = await reader.FindNextRereadAtAsync(nowUtc, cancellationToken);

        if (nextDue is not { } due)
        {
            return outcome.RetrySoon ? FallbackRetryDelay : null;
        }

        var wait = due - nowUtc;
        if (wait <= TimeSpan.Zero)
        {
            return outcome.Progressed ? TimeSpan.Zero : FallbackRetryDelay;
        }

        return outcome.RetrySoon && wait > FallbackRetryDelay ? FallbackRetryDelay : wait;
    }
}
