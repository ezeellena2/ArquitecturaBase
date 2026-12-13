using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

internal sealed class FormActionRoundService(
    IFormActionProcessor processor,
    IFormActionRunReader reader,
    TimeProvider timeProvider)
    : IFormActionRoundService
{
    private static readonly TimeSpan FallbackRetryDelay = TimeSpan.FromSeconds(30);

    public async Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken)
    {
        var progressed = await processor.ProcessNextAsync(null, cancellationToken);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var nextDue = await reader.FindNextDueAtAsync(nowUtc, cancellationToken);

        if (nextDue is not { } due)
        {
            return null;
        }

        var wait = due - nowUtc;
        return wait <= TimeSpan.Zero ? (progressed ? TimeSpan.Zero : FallbackRetryDelay) : wait;
    }
}
