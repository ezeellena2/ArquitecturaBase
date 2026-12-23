using ArquitecturaBase.Application.Modules.Lighthouse.Interfaces.Services;

namespace ArquitecturaBase.Infrastructure.Modules.Lighthouse;

/// <summary>A notice by event of a private module. The rehearsal only needs to see its queue in its installation.</summary>
public sealed class SignalChangedHandler(ISignalReviewService reviews)
{
    public Task HandleAsync(SignalChanged message, CancellationToken cancellationToken)
    {
        _ = message;
        return reviews.ReviewAsync(cancellationToken);
    }
}
