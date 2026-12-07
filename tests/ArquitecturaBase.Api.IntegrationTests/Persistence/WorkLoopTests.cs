using System.Threading.Channels;
using ArquitecturaBase.Infrastructure.Persistence.WorkNotices;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Persistence;

/// <summary>
/// ADR 0038, sin Docker: el bucle común de un worker. Al arrancar revisa una vez y hace todo lo vencido sin pausa. Después
/// duerme hasta un aviso de su trabajo o hasta la hora de lo próximo que vence; sin nada programado no se despierta solo. Un
/// aviso que llega mientras trabaja lo hace dar otra vuelta, y una falla espera con la escala común antes de reintentar.
/// </summary>
public sealed class WorkLoopTests
{
    private const string Work = "tests.loop";

    private static readonly DateTimeOffset Start = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task At_start_it_does_all_the_due_work_without_pausing()
    {
        await using var loop = await LoopUnderTest.StartAsync(worker => worker.AddPending(2));

        Assert.Equal(["run", "run", "idle", "next"], await loop.Worker.KindsAsync(4));
    }

    [Fact]
    public async Task A_notice_of_its_work_makes_it_run_again()
    {
        await using var loop = await LoopUnderTest.StartAsync();
        Assert.Equal(["idle", "next"], await loop.Worker.KindsAsync(2));

        loop.Worker.AddPending(1);
        loop.WakeUps.Wake(Work);

        Assert.Equal(["run", "idle", "next"], await loop.Worker.KindsAsync(3));
    }

    [Fact]
    public async Task Without_scheduled_work_it_does_not_wake_up_by_itself()
    {
        await using var loop = await LoopUnderTest.StartAsync();
        Assert.Equal(["idle", "next"], await loop.Worker.KindsAsync(2));

        loop.Clock.Advance(TimeSpan.FromDays(365));
        await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
        Assert.False(loop.Worker.HasEvents);

        loop.WakeUps.Wake(Work);
        Assert.Equal(["idle", "next"], await loop.Worker.KindsAsync(2));
    }

    [Fact]
    public async Task Scheduled_work_runs_at_its_time()
    {
        var dueAtUtc = Start.UtcDateTime.AddMinutes(5);
        await using var loop = await LoopUnderTest.StartAsync(worker => worker.ScheduleNext(dueAtUtc));
        Assert.Equal(["idle", "next"], await loop.Worker.KindsAsync(2));

        loop.Clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromTicks(1));
        loop.Clock.Advance(TimeSpan.FromTicks(1));

        var (kind, atUtc) = await loop.Worker.NextEventAsync();
        Assert.Equal("idle", kind);
        Assert.True(atUtc >= dueAtUtc, $"It ran at {atUtc:O}, before {dueAtUtc:O}.");
    }

    [Fact]
    public async Task A_notice_while_it_works_makes_it_run_once_more()
    {
        TaskCompletionSource? gate = null;
        await using var loop = await LoopUnderTest.StartAsync(worker => gate = worker.BlockNextRun());
        Assert.Equal("blocked", (await loop.Worker.NextEventAsync()).Kind);

        loop.WakeUps.Wake(Work);
        gate!.SetResult();

        Assert.Equal(["idle", "next", "idle", "next"], await loop.Worker.KindsAsync(4));
    }

    [Fact]
    public async Task After_a_failure_it_waits_with_the_common_scale_and_tries_again()
    {
        await using var loop = await LoopUnderTest.StartAsync(worker => worker.FailNextRun());
        Assert.Equal("fail", (await loop.Worker.NextEventAsync()).Kind);

        // Un aviso no corta la espera: queda para la vuelta siguiente.
        loop.WakeUps.Wake(Work);

        // El bucle corre en otro hilo y pone su espera cuando puede: el reloj avanza de a poco hasta que reintenta, y la hora
        // del reintento dice si esperó.
        var (kind, atUtc) = await loop.AdvanceUntilNextEventAsync(TimeSpan.FromMilliseconds(100));
        var wait = WorkLoop<ScriptedWorker>.AfterFailure.DelayAfter(1);
        Assert.Equal("idle", kind);
        Assert.True(atUtc >= Start.UtcDateTime + wait, $"It tried again at {atUtc:O}, before the wait ended.");
    }

    [Fact]
    public async Task Due_work_it_cannot_take_does_not_make_it_spin()
    {
        // Lo vencido que tiene tomado otro: la consulta de la hora no lo deja afuera.
        await using var loop = await LoopUnderTest.StartAsync(worker => worker.AlwaysDueAt(Start.UtcDateTime.AddMinutes(-1)));

        // La primera vez puede ser una carrera y vuelve enseguida; la segunda espera la escala.
        Assert.Equal(["idle", "next", "idle", "next"], await loop.Worker.KindsAsync(4));
        await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
        Assert.False(loop.Worker.HasEvents);

        var (kind, atUtc) = await loop.AdvanceUntilNextEventAsync(TimeSpan.FromMilliseconds(100));
        var wait = WorkLoop<ScriptedWorker>.AfterFailure.DelayAfter(1);
        Assert.Equal("idle", kind);
        Assert.True(atUtc >= Start.UtcDateTime + wait, $"It looked again at {atUtc:O}, before the wait ended.");
    }

    [Fact]
    public async Task Stopping_ends_its_wait()
    {
        var loop = await LoopUnderTest.StartAsync();
        Assert.Equal(["idle", "next"], await loop.Worker.KindsAsync(2));

        await loop.Worker.StopAsync(Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await loop.DisposeAsync();
    }

    private sealed class LoopUnderTest : IAsyncDisposable
    {
        private LoopUnderTest(WorkWakeUps wakeUps, FakeTimeProvider clock, ScriptedWorker worker)
        {
            WakeUps = wakeUps;
            Clock = clock;
            Worker = worker;
        }

        public WorkWakeUps WakeUps { get; }

        public FakeTimeProvider Clock { get; }

        public ScriptedWorker Worker { get; }

        public static async Task<LoopUnderTest> StartAsync(Action<ScriptedWorker>? arrange = null)
        {
            var wakeUps = new WorkWakeUps();
            var clock = new FakeTimeProvider(Start);
            var worker = new ScriptedWorker(wakeUps, clock);
            arrange?.Invoke(worker);
            await worker.StartAsync(Ct);
            return new LoopUnderTest(wakeUps, clock, worker);
        }

        /// <summary>Avanza el reloj de a <paramref name="step"/> hasta que el worker anota algo.</summary>
        public async Task<(string Kind, DateTime AtUtc)> AdvanceUntilNextEventAsync(TimeSpan step)
        {
            for (var i = 0; i < 300; i++)
            {
                Clock.Advance(step);
                if (await Worker.TryNextEventAsync(TimeSpan.FromMilliseconds(50)) is { } next)
                {
                    return next;
                }
            }

            throw new TimeoutException("The worker never ran again.");
        }

        public async ValueTask DisposeAsync()
        {
            await Worker.StopAsync(CancellationToken.None);
            Worker.Dispose();
        }
    }

    /// <summary>Un worker de prueba: cada llamada del bucle queda anotada con la hora del reloj falso.</summary>
    internal sealed class ScriptedWorker(WorkWakeUps wakeUps, FakeTimeProvider clock)
        : WorkLoop<ScriptedWorker>(wakeUps, clock, NullLogger.Instance), IWorkListener
    {
        private readonly Channel<(string Kind, DateTime AtUtc)> _events = Channel.CreateUnbounded<(string, DateTime)>();
        private readonly Queue<DateTime?> _nextDue = new();
        private int _pending;
        private Exception? _failure;
        private TaskCompletionSource? _gate;
        private DateTime? _alwaysDueAtUtc;

        public static IReadOnlyCollection<string> Works => [Work];

        public static IReadOnlyCollection<Type> Tables => [];

        public bool HasEvents => _events.Reader.TryPeek(out _);

        public void AddPending(int count) => Interlocked.Add(ref _pending, count);

        public void ScheduleNext(DateTime? dueAtUtc)
        {
            lock (_nextDue)
            {
                _nextDue.Enqueue(dueAtUtc);
            }
        }

        public void FailNextRun() => Volatile.Write(ref _failure, new InvalidOperationException("Scripted failure."));

        public void AlwaysDueAt(DateTime dueAtUtc) => _alwaysDueAtUtc = dueAtUtc;

        public TaskCompletionSource BlockNextRun()
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref _gate, gate);
            return gate;
        }

        public async Task<(string Kind, DateTime AtUtc)> NextEventAsync()
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            patience.CancelAfter(TimeSpan.FromSeconds(10));
            return await _events.Reader.ReadAsync(patience.Token);
        }

        public async Task<(string Kind, DateTime AtUtc)?> TryNextEventAsync(TimeSpan patience)
        {
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            waiting.CancelAfter(patience);
            try
            {
                return await _events.Reader.ReadAsync(waiting.Token);
            }
            catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
            {
                return null;
            }
        }

        public async Task<string[]> KindsAsync(int count)
        {
            var kinds = new string[count];
            for (var i = 0; i < count; i++)
            {
                kinds[i] = (await NextEventAsync()).Kind;
            }

            return kinds;
        }

        protected override async Task<bool> RunDueAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Exchange(ref _failure, null) is { } failure)
            {
                Record("fail");
                throw failure;
            }

            if (Interlocked.Exchange(ref _gate, null) is { } gate)
            {
                Record("blocked");
                await gate.Task.WaitAsync(cancellationToken);
            }

            if (Interlocked.Decrement(ref _pending) >= 0)
            {
                Record("run");
                return true;
            }

            Interlocked.Increment(ref _pending);
            Record("idle");
            return false;
        }

        protected override Task<DateTime?> NextDueAtUtcAsync(CancellationToken cancellationToken)
        {
            Record("next");
            lock (_nextDue)
            {
                return Task.FromResult(_alwaysDueAtUtc ?? (_nextDue.Count > 0 ? _nextDue.Dequeue() : null));
            }
        }

        private void Record(string kind) => _events.Writer.TryWrite((kind, clock.GetUtcNow().UtcDateTime));
    }
}
