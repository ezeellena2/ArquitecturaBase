using Microsoft.Extensions.Hosting;

namespace ArquitecturaBase.Infrastructure.Messaging;

internal static class HostStartup
{
    /// <summary>Returns false if shutdown wins the race with the host's startup notification.</summary>
    internal static async Task<bool> WaitForStartupAsync(this IHostApplicationLifetime lifetime, CancellationToken stoppingToken)
    {
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var onStarted = lifetime.ApplicationStarted.Register(() => ready.TrySetResult(true));
        await using var onStopping = stoppingToken.Register(() => ready.TrySetResult(false));
        return await ready.Task;
    }
}
