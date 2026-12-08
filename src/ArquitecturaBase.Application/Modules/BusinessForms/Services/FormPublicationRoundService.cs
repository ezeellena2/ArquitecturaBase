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
    public async Task<TimeSpan?> ProcessNextAsync(Guid? readyOperationId, CancellationToken cancellationToken)
    {
        await processor.ProcessNextAsync(readyOperationId, cancellationToken, channelSignaled: readyOperationId.HasValue);
        if (await reader.FindNextCheckAtAsync(cancellationToken) is not { } due)
        {
            return null;
        }

        var wait = due - timeProvider.GetUtcNow().UtcDateTime;
        return wait <= TimeSpan.Zero ? TimeSpan.Zero : wait;
    }
}
