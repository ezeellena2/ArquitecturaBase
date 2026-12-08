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
    public async Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken)
    {
        await processor.ProcessDueAsync(cancellationToken);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        if (await reader.FindNextRereadAtAsync(nowUtc, cancellationToken) is not { } due)
        {
            return null;
        }

        var wait = due - nowUtc;
        return wait <= TimeSpan.Zero ? TimeSpan.Zero : wait;
    }
}
