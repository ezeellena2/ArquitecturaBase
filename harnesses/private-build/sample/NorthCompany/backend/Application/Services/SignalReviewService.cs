using ArquitecturaBase.Application.Modules.Lighthouse.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Lighthouse.Interfaces.Services;

namespace ArquitecturaBase.Application.Modules.Lighthouse.Services;

internal sealed class SignalReviewService(ISignalReader signals) : ISignalReviewService
{
    public Task ReviewAsync(CancellationToken cancellationToken) => signals.ListAsync(cancellationToken);
}
