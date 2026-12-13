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
        var progressed = await processor.ProcessNextAsync(readyOperationId, cancellationToken, channelSignaled: readyOperationId.HasValue);
        var nextDue = await reader.FindNextCheckAtAsync(cancellationToken);

        if (nextDue is not { } due)
        {
            return null;
        }

        var wait = due - timeProvider.GetUtcNow().UtcDateTime;
        return wait <= TimeSpan.Zero ? (progressed ? TimeSpan.Zero : FallbackRetryDelay) : wait;
    }
}
