using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Connection;
using ArquitecturaBase.Application.Modules.Arca.Services.Connection;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.Arca;
using ArquitecturaBase.Domain.Modules.Arca.Connection;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.Arca.Connection;

public sealed class ArcaPlatformRobotRoundServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Round_runs_due_platform_side_and_schedules_waiting_or_running_run()
    {
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        var processor = new ProbeRobotProcessor();
        var runs = new FakeArcaRobotRuns();
        var service = new ArcaPlatformRobotRoundService(processor, runs, clock);

        Assert.Null(await service.RunAsync(Ct));
        Assert.Equal(1, processor.Runs);

        var scheduled = ArcaRobotRun.SchedulePlatform(Guid.CreateVersion7(), now.UtcDateTime.AddSeconds(20));
        runs.Runs.Add(scheduled);
        Assert.Equal(TimeSpan.FromSeconds(20), await service.RunAsync(Ct));
        Assert.Equal(2, processor.Runs);

        scheduled.Reschedule(now.UtcDateTime);
        Assert.Equal(TimeSpan.FromSeconds(30), await service.RunAsync(Ct));
    }

    [Fact]
    public async Task An_unexpected_exception_reaches_the_messaging_guard_unchanged_while_cancellation_propagates()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        var runs = new FakeArcaRobotRuns();
        var failing = new ArcaPlatformRobotRoundService(
            new ProbeRobotProcessor { Failure = new TimeoutException("Playwright failed for 20-12345678-9") }, runs, clock);

        // M4: the round does not wrap it, so the one guard of Wolverine keeps the real type and drops the text.
        await Assert.ThrowsAsync<TimeoutException>(() => failing.RunAsync(Ct));

        var canceled = new ArcaPlatformRobotRoundService(
            new ProbeRobotProcessor { Failure = new OperationCanceledException("canceled") }, runs, clock);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled.RunAsync(Ct));
    }

    private sealed class ProbeRobotProcessor : IArcaPlatformRobotProcessor
    {
        public Exception? Failure { get; init; }
        public int Runs { get; private set; }

        public Task ProcessDuePlatformAsync(CancellationToken cancellationToken)
        {
            Runs++;
            if (Failure is not null) throw Failure;
            return Task.CompletedTask;
        }
    }
}
