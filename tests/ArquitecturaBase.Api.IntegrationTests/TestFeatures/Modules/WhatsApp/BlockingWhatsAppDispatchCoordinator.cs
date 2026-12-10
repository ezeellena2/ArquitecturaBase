using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;

internal sealed class BlockingWhatsAppDispatchCoordinator(TaskCompletionSource acquiring) : IWhatsAppDispatchCoordinator
{
    public async Task<IWhatsAppDispatchLease> AcquireAsync(PhoneNumber recipient, CancellationToken cancellationToken)
    {
        acquiring.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        throw new InvalidOperationException("The turn acquisition was expected to be canceled.");
    }

    public async Task<IWhatsAppDispatchLease?> TryAcquireAsync(PhoneNumber recipient, CancellationToken cancellationToken) =>
        await AcquireAsync(recipient, cancellationToken);
}
