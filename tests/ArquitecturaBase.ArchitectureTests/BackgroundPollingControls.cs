using System.Threading.Channels;
using Microsoft.Extensions.Hosting;

namespace ArquitecturaBase.ArchitectureTests.BackgroundPolling.HostedControls
{
    // Casos de control de IHostedService / BackgroundService: ninguno se registra ni se ejecuta; sólo importa su IL.

    internal sealed class ControlDelayPollingBackgroundService : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }
    }

    internal sealed class ControlTimerPollingBackgroundService : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
            }
        }
    }

    internal sealed class ControlUndeclaredBackgroundService : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
    }

    internal sealed class ControlDeclaredChannelBackgroundService : BackgroundService
    {
        private readonly Channel<int> _channel = Channel.CreateBounded<int>(4);

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (await _channel.Reader.WaitToReadAsync(stoppingToken))
            {
            }
        }
    }

    internal sealed class ControlStartup : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
    }
}

namespace ArquitecturaBase.ArchitectureTests.BackgroundPolling.ApplicationControls
{
    // Casos de control para servicios de Application: ninguno se registra ni se ejecuta; sólo importa su IL.

    internal sealed class ControlPollingApplicationService
    {
        public static Task PollAsync(CancellationToken cancellationToken) =>
            Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
    }

    internal sealed class ControlDeclaredRequestWaitService
    {
        public static Task WaitForCompletionAsync(CancellationToken cancellationToken) =>
            Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
    }

    internal sealed class ControlRoundService
    {
        public static Task RunRoundAsync(CancellationToken cancellationToken) =>
            Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
    }
}
