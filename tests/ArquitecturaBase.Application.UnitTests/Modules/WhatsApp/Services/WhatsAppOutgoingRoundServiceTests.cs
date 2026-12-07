using System.Threading.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>
/// ADR 0039 (MW2d): la vuelta de la salida de un contacto manda su próximo envío y dice cuándo hace falta otra. El ritmo de la persona
/// (6 s) espera en memoria y vuelve enseguida; un reintento o la recuperación de un envío que quedó en curso vuelven como un plazo,
/// que el handler programa; sin nada pendiente, ninguna. Cada espera del reloj falso se observa antes de avanzarlo.
/// </summary>
public sealed class WhatsAppOutgoingRoundServiceTests
{
    private static readonly Guid ContactId = Guid.NewGuid();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_contact_with_nothing_left_to_send_asks_for_no_other_round()
    {
        var host = new Host();

        Assert.Null(await host.Service.ProcessContactAsync(ContactId, Ct));
        Assert.Equal([ContactId], host.Runs);
        Assert.Equal([ContactId], host.Queue.Reads);
    }

    [Fact]
    public async Task A_send_that_can_go_now_comes_back_at_once()
    {
        var host = new Host();
        host.Queue.NextDispatchAt = host.NowUtc;

        Assert.Equal(TimeSpan.Zero, await host.Service.ProcessContactAsync(ContactId, Ct));
    }

    [Fact]
    public async Task The_pace_of_the_person_waits_in_memory_and_comes_back_at_once()
    {
        var host = new Host();
        host.Queue.NextDispatchAt = host.NowUtc.AddSeconds(6);

        var round = host.Service.ProcessContactAsync(ContactId, Ct);

        Assert.Equal(TimeSpan.FromSeconds(6), await host.Clock.NextTimerAsync(Ct));
        Assert.False(round.IsCompleted);
        host.Clock.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal(TimeSpan.Zero, await round);
    }

    [Fact]
    public async Task A_send_waiting_for_its_next_attempt_comes_back_as_a_delay_to_schedule()
    {
        var host = new Host();
        host.Queue.NextDispatchAt = host.NowUtc.AddSeconds(30);

        Assert.Equal(TimeSpan.FromSeconds(30), await host.Service.ProcessContactAsync(ContactId, Ct));
    }

    [Fact]
    public async Task Stopping_during_a_wait_in_memory_cancels_it()
    {
        var host = new Host();
        host.Queue.NextDispatchAt = host.NowUtc.AddSeconds(3);
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var round = host.Service.ProcessContactAsync(ContactId, stopping.Token);
        await host.Clock.NextTimerAsync(Ct);
        await stopping.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => round);
    }

    private sealed class Host : IWhatsAppOutgoingProcessor
    {
        public Host() => Service = new(this, Queue, Clock);

        public WaitingClock Clock { get; } = new(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        public DateTime NowUtc => Clock.GetUtcNow().UtcDateTime;
        public QueueReader Queue { get; } = new();
        public WhatsAppOutgoingRoundService Service { get; }
        public List<Guid> Runs { get; } = [];

        public Task<bool> RunContactAsync(Guid contactId, CancellationToken cancellationToken)
        {
            Runs.Add(contactId);
            return Task.FromResult(true);
        }
    }

    /// <summary>Cuándo puede salir el próximo envío del contacto; la lista del arranque no se usa acá.</summary>
    private sealed class QueueReader : IWhatsAppOutgoingQueueReader
    {
        public DateTime? NextDispatchAt { get; set; }
        public List<Guid> Reads { get; } = [];

        public Task<DateTime?> FindNextDispatchAtAsync(Guid contactId, CancellationToken cancellationToken)
        {
            Reads.Add(contactId);
            return Task.FromResult(NextDispatchAt);
        }

        public Task<IReadOnlyList<Guid>> ListAwaitingContactsAsync(IReadOnlyCollection<Guid> excluded, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    /// <summary>Un reloj falso que avisa cada espera que arranca, así el test la observa antes de avanzarlo.</summary>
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
