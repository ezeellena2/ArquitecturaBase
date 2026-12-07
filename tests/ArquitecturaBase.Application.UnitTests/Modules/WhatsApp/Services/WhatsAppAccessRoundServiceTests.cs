using System.Threading.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>
/// ADR 0039 (MW3): la vuelta de la cola de acceso de WhatsApp manda la siguiente entrega lista y dice cuándo hace falta otra. El ritmo
/// de 6 s espera en memoria y vuelve enseguida; un plazo mayor vuelve para programarse en Wolverine; si el host se apaga o no queda
/// nada, ninguna; y ninguna excepción de terceros sale con su texto.
/// </summary>
public sealed class WhatsAppAccessRoundServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task With_nothing_waiting_it_asks_for_no_other_round()
    {
        var host = new Host();

        Assert.Null(await host.Service.ProcessNextAsync(Ct));
        Assert.Equal(1, host.Runs);
        Assert.Equal([WhatsAppAccessRoundService.Channel], host.Reader.Channels);
    }

    [Fact]
    public async Task A_delivery_ready_now_comes_back_at_once()
    {
        var host = new Host();
        host.Reader.NextAvailableAt = host.NowUtc;

        Assert.Equal(TimeSpan.Zero, await host.Service.ProcessNextAsync(Ct));
    }

    [Fact]
    public async Task A_six_second_retry_waits_in_memory_and_comes_back_at_once()
    {
        var host = new Host();
        host.Reader.NextAvailableAt = host.NowUtc.AddSeconds(6);

        var round = host.Service.ProcessNextAsync(Ct);

        Assert.Equal(TimeSpan.FromSeconds(6), await host.Clock.NextTimerAsync(Ct));
        Assert.False(round.IsCompleted);
        host.Clock.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal(TimeSpan.Zero, await round);
    }

    [Fact]
    public async Task A_longer_retry_comes_back_as_a_delay_to_schedule()
    {
        var host = new Host();
        host.Reader.NextAvailableAt = host.NowUtc.AddSeconds(30);

        Assert.Equal(TimeSpan.FromSeconds(30), await host.Service.ProcessNextAsync(Ct));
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
        host.Reader.NextAvailableAt = host.NowUtc.AddSeconds(4);
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var round = host.Service.ProcessNextAsync(stopping.Token);
        await host.Clock.NextTimerAsync(Ct);
        await stopping.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => round);
    }

    [Fact]
    public async Task An_unexpected_exception_never_exposes_third_party_text()
    {
        var host = new Host { Failure = new InvalidOperationException("Meta failed for +5493515550101") };

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => host.Service.ProcessNextAsync(Ct));

        Assert.DoesNotContain("+5493515550101", exception.Message, StringComparison.Ordinal);
        Assert.Null(exception.InnerException);
    }

    private sealed class Host : IWhatsAppAccessProcessor
    {
        public Host() => Service = new(this, Reader, Clock);

        public WaitingClock Clock { get; } = new(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        public DateTime NowUtc => Clock.GetUtcNow().UtcDateTime;
        public DeliveryReaderDouble Reader { get; } = new();
        public WhatsAppAccessRoundService Service { get; }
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
            Assert.Equal(WhatsAppAccessRoundService.MessageTypes, messageTypes);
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
