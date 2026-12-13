using Microsoft.Extensions.Hosting;

namespace ArquitecturaBase.Infrastructure.Messaging;

/// <summary>
/// ADR 0040 (AB-345): después de <c>ApplicationStarted</c> corre <see cref="DisabledModuleMessageRelease"/> sobre los avisos
/// estacionados de los módulos prendidos, hasta que termina o se apaga el host.
/// </summary>
internal sealed class DisabledModuleMessagesStartup(
    DisabledModuleMessageRelease release,
    IHostApplicationLifetime lifetime)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!await StartedAsync(stoppingToken))
        {
            return;
        }

        try
        {
            await release.ReleaseAtStartupAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stopped first: the next startup releases them.
        }
    }

    private async Task<bool> StartedAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var onStarted = lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        await using var onStopping = stoppingToken.Register(() => started.TrySetCanceled(stoppingToken));
        try
        {
            await started.Task;
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
