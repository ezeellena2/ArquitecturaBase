using System.Threading.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Emails;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Emails;
using ArquitecturaBase.Application.Services.Delivery;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Services.Delivery;

/// <summary>
/// ADR 0039 (MW3): la vuelta del correo manda la siguiente entrega lista y dice cuándo hace falta otra. Un reintento corto espera en
/// memoria y vuelve enseguida; uno más largo vuelve como un plazo que el handler programa; si el host se está apagando o no queda
/// nada, ninguna; y ninguna excepción de terceros sale con su texto.
/// </summary>
public sealed class EmailDeliveryRoundServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task With_nothing_waiting_it_asks_for_no_other_round()
    {
        var host = new Host();

        Assert.Null(await host.Service.ProcessNextAsync(Ct));
        Assert.Equal(1, host.Runs);
        Assert.Equal([EmailDeliveryRoundService.Channel], host.Reader.Channels);
    }

    [Fact]
    public async Task A_delivery_ready_now_comes_back_at_once()
    {
        var host = new Host();
        host.Reader.NextAvailableAt = host.NowUtc;

        Assert.Equal(TimeSpan.Zero, await host.Service.ProcessNextAsync(Ct));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public async Task A_short_retry_up_to_five_seconds_waits_in_memory_and_comes_back_at_once(int seconds)
    {
        var host = new Host();
        host.Reader.NextAvailableAt = host.NowUtc.AddSeconds(seconds);

        var round = host.Service.ProcessNextAsync(Ct);

        Assert.Equal(TimeSpan.FromSeconds(seconds), await host.Clock.NextTimerAsync(Ct));
        Assert.False(round.IsCompleted);
        host.Clock.Advance(TimeSpan.FromSeconds(seconds));
        Assert.Equal(TimeSpan.Zero, await round);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(30)]
    public async Task A_longer_retry_comes_back_as_a_delay_to_schedule(int seconds)
    {
        var host = new Host();
        host.Reader.NextAvailableAt = host.NowUtc.AddSeconds(seconds);

        Assert.Equal(TimeSpan.FromSeconds(seconds), await host.Service.ProcessNextAsync(Ct));
    }

    [Fact]
    public async Task When_the_processor_stopped_for_shutdown_no_other_round_is_asked_for()
    {
        var host = new Host { Continued = false };
        host.Reader.NextAvailableAt = host.NowUtc;

        Assert.Null(await host.Service.ProcessNextAsync(Ct));
        Assert.Empty(host.Reader.Channels);
    }

    [Fact]
    public async Task Stopping_during_a_wait_in_memory_cancels_it()
    {
        var host = new Host();
        host.Reader.NextAvailableAt = host.NowUtc.AddSeconds(3);
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var round = host.Service.ProcessNextAsync(stopping.Token);
        await host.Clock.NextTimerAsync(Ct);
        await stopping.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => round);
    }

    [Fact]
    public async Task An_unexpected_exception_reaches_the_messaging_guard_unchanged()
    {
        var host = new Host { Failure = new TimeoutException("SMTP failed for ana@example.com") };

        // M4: the round does not wrap it, so the consumer records the exception type without its message.
        await Assert.ThrowsAsync<TimeoutException>(() => host.Service.ProcessNextAsync(Ct));
    }

    private sealed class Host : IEmailDeliveryProcessor
    {
        public Host() => Service = new(this, Reader, Clock);

        public WaitingClock Clock { get; } = new(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        public DateTime NowUtc => Clock.GetUtcNow().UtcDateTime;
        public DeliveryReaderDouble Reader { get; } = new();
        public EmailDeliveryRoundService Service { get; }
        public int Runs { get; private set; }
        public bool Continued { get; init; } = true;
        public Exception? Failure { get; init; }

        public Task<bool> RunNextAsync(CancellationToken cancellationToken)
        {
            Runs++;
            if (Failure is not null) throw Failure;
            return Task.FromResult(Continued);
        }
    }

    private sealed class DeliveryReaderDouble : IDeliveryReader
    {
        public DateTime? NextAvailableAt { get; set; }
        public List<string> Channels { get; } = [];

        public Task<DateTime?> FindNextAvailableAtAsync(
            string channel, IReadOnlyCollection<string> messageTypes, DateTime nowUtc, CancellationToken cancellationToken)
        {
            Channels.Add(channel);
            Assert.Equal([nameof(EmailMessage)], messageTypes);
            return Task.FromResult(NextAvailableAt);
        }
    }

    private sealed class WaitingClock(DateTimeOffset now) : FakeTimeProvider(now)
    {
        private readonly Channel<TimeSpan> _timers = Channel.CreateUnbounded<TimeSpan>();

        public Task<TimeSpan> NextTimerAsync(CancellationToken cancellationToken) =>
            _timers.Reader.ReadAsync(cancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            _timers.Writer.TryWrite(dueTime);
            return timer;
        }
    }
}
