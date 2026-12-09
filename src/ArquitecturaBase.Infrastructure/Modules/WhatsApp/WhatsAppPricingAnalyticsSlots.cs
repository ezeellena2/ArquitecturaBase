namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

/// <summary>Bounds all live usage requests in this host, including the reads while Redis is unavailable.</summary>
internal sealed class WhatsAppPricingAnalyticsSlots : IDisposable
{
    private const int MaximumConcurrentReads = 2;
    private readonly SemaphoreSlim slots = new(MaximumConcurrentReads, MaximumConcurrentReads);

    public Task<bool> TryEnterAsync(CancellationToken cancellationToken) => slots.WaitAsync(0, cancellationToken);
    public void Exit() => slots.Release();
    public void Dispose() => slots.Dispose();
}
