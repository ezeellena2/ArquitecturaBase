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
        var progressed = await processor.ProcessDueAsync(cancellationToken);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        if (await reader.FindNextRereadAtAsync(nowUtc, cancellationToken) is not { } due)
        {
            return null;
        }

        var wait = due - nowUtc;
        return wait <= TimeSpan.Zero ? (progressed ? TimeSpan.Zero : FallbackRetryDelay) : wait;
    }
}
