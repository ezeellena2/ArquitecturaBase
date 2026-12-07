using ArquitecturaBase.Infrastructure.Persistence.WorkNotices;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Persistence;

/// <summary>
/// ADR 0038, sin Docker: el despertador de un worker. Duerme hasta un aviso de los trabajos que escucha o hasta la hora de lo
/// que tiene programado; sin hora, sólo un aviso lo despierta. Un aviso que llega antes de que espere no se pierde, varios se
/// juntan en uno y un aviso despierta a todos los que esperan.
/// </summary>
public sealed class WorkWakeUpTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_notice_before_the_wait_ends_it_at_once()
    {
        var wakeUps = new WorkWakeUps();
        using var wakeUp = wakeUps.Listen(["work"]);
        wakeUps.Wake("work");

        Assert.True(await wakeUp.WaitAsync(null, new FakeTimeProvider(), Ct));
    }

    [Fact]
    public async Task Notices_before_a_wait_count_once()
    {
        var wakeUps = new WorkWakeUps();
        var clock = new FakeTimeProvider();
        using var wakeUp = wakeUps.Listen(["work"]);
        wakeUps.Wake("work");
        wakeUps.Wake("work");

        Assert.True(await wakeUp.WaitAsync(TimeSpan.Zero, clock, Ct));
        Assert.False(await wakeUp.WaitAsync(TimeSpan.Zero, clock, Ct));
    }

    [Fact]
    public async Task Without_a_notice_the_wait_ends_at_its_time()
    {
        using var wakeUp = new WorkWakeUps().Listen(["work"]);
        var clock = new FakeTimeProvider();

        // El plazo queda registrado en el reloj antes de que WaitAsync devuelva la tarea.
        var wait = wakeUp.WaitAsync(TimeSpan.FromMinutes(5), clock, Ct);
        clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromTicks(1));
        Assert.False(wait.IsCompleted);
        clock.Advance(TimeSpan.FromTicks(1));

        Assert.False(await wait);
    }

    [Fact]
    public async Task A_wait_until_an_hour_already_past_ends_at_once()
    {
        using var wakeUp = new WorkWakeUps().Listen(["work"]);
        var clock = new FakeTimeProvider();

        Assert.False(await wakeUp.WaitUntilAsync(clock.GetUtcNow().UtcDateTime, clock, Ct));
    }

    [Fact]
    public async Task A_wait_until_an_hour_ends_at_that_hour()
    {
        using var wakeUp = new WorkWakeUps().Listen(["work"]);
        var clock = new FakeTimeProvider();
        var dueAtUtc = clock.GetUtcNow().UtcDateTime.AddMinutes(5);

        var wait = wakeUp.WaitUntilAsync(dueAtUtc, clock, Ct);
        clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromTicks(1));
        Assert.False(wait.IsCompleted);
        clock.Advance(TimeSpan.FromTicks(1));

        Assert.False(await wait);
    }

    [Fact]
    public async Task Without_a_time_only_a_notice_ends_the_wait()
    {
        var wakeUps = new WorkWakeUps();
        using var wakeUp = wakeUps.Listen(["work"]);
        var clock = new FakeTimeProvider();

        var wait = wakeUp.WaitAsync(null, clock, Ct);
        clock.Advance(TimeSpan.FromDays(365));
        Assert.False(wait.IsCompleted);
        wakeUps.Wake("work");

        Assert.True(await wait);
    }

    [Fact]
    public async Task A_notice_ends_every_wait_in_progress()
    {
        var wakeUps = new WorkWakeUps();
        using var wakeUp = wakeUps.Listen(["work"]);
        var clock = new FakeTimeProvider();

        var first = wakeUp.WaitAsync(null, clock, Ct);
        var second = wakeUp.WaitAsync(TimeSpan.FromMinutes(1), clock, Ct);
        wakeUps.Wake("work");

        Assert.True(await first);
        Assert.True(await second);
        Assert.False(await wakeUp.WaitAsync(TimeSpan.Zero, clock, Ct));
    }

    [Fact]
    public async Task Stopping_the_host_cancels_the_wait()
    {
        using var wakeUp = new WorkWakeUps().Listen(["work"]);
        using var stopping = new CancellationTokenSource();

        var wait = wakeUp.WaitAsync(null, new FakeTimeProvider(), stopping.Token);
        await stopping.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
    }

    [Fact]
    public async Task A_worker_wakes_only_for_the_works_it_listens_to()
    {
        var wakeUps = new WorkWakeUps();
        var clock = new FakeTimeProvider();
        using var outgoing = wakeUps.Listen(["outgoing"]);
        using var both = wakeUps.Listen(["inbound", "outgoing"]);

        wakeUps.Wake("inbound");

        Assert.False(await outgoing.WaitAsync(TimeSpan.Zero, clock, Ct));
        Assert.True(await both.WaitAsync(TimeSpan.Zero, clock, Ct));
    }

    [Fact]
    public async Task Waking_all_wakes_every_worker()
    {
        var wakeUps = new WorkWakeUps();
        var clock = new FakeTimeProvider();
        using var first = wakeUps.Listen(["first"]);
        using var second = wakeUps.Listen(["second"]);

        wakeUps.WakeAll();

        Assert.True(await first.WaitAsync(TimeSpan.Zero, clock, Ct));
        Assert.True(await second.WaitAsync(TimeSpan.Zero, clock, Ct));
    }

    [Fact]
    public async Task A_worker_that_stopped_listening_is_not_woken()
    {
        var wakeUps = new WorkWakeUps();
        var wakeUp = wakeUps.Listen(["work"]);
        wakeUp.Dispose();

        wakeUps.Wake("work");
        wakeUps.WakeAll();

        Assert.False(await wakeUp.WaitAsync(TimeSpan.Zero, new FakeTimeProvider(), Ct));
    }
}
