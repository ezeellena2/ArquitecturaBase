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

    internal sealed class ControlUndeclaredDirectHostedService : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    internal sealed class ControlTimerDirectHostedService : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            using var timer = TimeProvider.System.CreateTimer(_ => { }, null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    internal sealed class ControlDeclaredOneShotHostedService : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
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

    internal sealed class ControlTimeProviderTimerApplicationService
    {
        public static ITimer Schedule() =>
            TimeProvider.System.CreateTimer(_ => { }, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    internal sealed class ControlSleepApplicationService
    {
        public static void Block() => Thread.Sleep(50);
    }

    internal sealed class ControlDeclaredRequestWaitService
    {
        public static Task WaitForCompletionAsync(CancellationToken cancellationToken) =>
            Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
    }

    public interface IControlBoundRoundService
    {
        Task RunRoundAsync(CancellationToken cancellationToken);
    }

    internal sealed class ControlBoundRoundService : IControlBoundRoundService
    {
        public Task RunRoundAsync(CancellationToken cancellationToken) =>
            Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
    }

    internal sealed class ControlUnboundRoundService
    {
        public static Task RunRoundAsync(CancellationToken cancellationToken) =>
            Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
    }
}

namespace ArquitecturaBase.ArchitectureTests.BackgroundPolling.HandlerControls
{
    using ArquitecturaBase.ArchitectureTests.BackgroundPolling.ApplicationControls;

    public sealed class ControlBoundPendingHandler(IControlBoundRoundService service)
    {
        public Task HandleAsync(Guid id, CancellationToken cancellationToken) => service.RunRoundAsync(cancellationToken);
    }
}

namespace ArquitecturaBase.ArchitectureTests.BackgroundPolling.TechnicalControls
{
    // Casos de control para tipos no-IHostedService en Infrastructure o Api (procesadores delegados, helpers, etc.).

    internal sealed class ControlHelperProcessor
    {
        public static Task WaitAsync(CancellationToken cancellationToken) =>
            Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
    }

    internal sealed class ControlTimeProviderTimerProcessor
    {
        public static ITimer Start() =>
            TimeProvider.System.CreateTimer(_ => { }, null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    internal sealed class ControlThreadingTimerProcessor
    {
        public static Timer Start() => new(_ => { }, null, 1000, 1000);
    }

    internal sealed class ControlTimersTimerProcessor
    {
        public static System.Timers.Timer Start() => new(1000);
    }

    internal sealed class ControlSleepProcessor
    {
        public static void Wait() => Thread.Sleep(100);
    }

    internal sealed class ControlWaitHandleProcessor
    {
        public static bool Wait(WaitHandle handle) => handle.WaitOne(100);
    }

    internal sealed class ControlDeclaredTechnicalWait
    {
        public static Task BoundedRetryAsync(CancellationToken cancellationToken) =>
            Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
    }
}
