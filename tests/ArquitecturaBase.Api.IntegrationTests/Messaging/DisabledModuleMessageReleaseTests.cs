using System.Threading.Channels;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Wolverine.Persistence.Durability.ScheduledMessageManagement;

namespace ArquitecturaBase.Api.IntegrationTests.Messaging;

/// <summary>
/// ADR 0040 (AB-345): al arrancar, <see cref="DisabledModuleMessageRelease"/> suelta los avisos estacionados de los módulos
/// prendidos. Reintenta una falla pasajera hasta completar con <c>/health</c> en Degraded mientras tanto, recorre los estacionados
/// sin depender de su orden (todos tienen la misma hora) y sigue hasta que lo suelto se procesa, aunque otra revisión con el
/// módulo apagado lo vuelva a estacionar. Corre contra un almacén falso de mensajes programados, sin base.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class DisabledModuleMessageReleaseTests(ApiFactory factory)
{
    private const string Enabled = "Tests.Modules.On.Notice";
    private const string Disabled = "Tests.Modules.Off.Notice";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_transient_failure_is_retried_until_the_release_completes_and_readiness_shows_it_meanwhile()
    {
        var store = new FakeScheduledMessages(handleWhenDue: true);
        var notice = store.Park(Enabled);
        store.FailNext(new TimeoutException("synthetic database timeout"));
        var clock = new RetryClock();
        var release = Release(store, clock);
        var health = new DisabledModuleMessagesHealthCheck(release);

        var run = release.ReleaseAtStartupAsync(Ct);
        var delay = await WaitForRetryAsync(clock, run);

        Assert.Equal(TimeSpan.FromSeconds(5), delay);
        Assert.Equal(HealthStatus.Degraded, (await health.CheckHealthAsync(new HealthCheckContext(), Ct)).Status);
        Assert.Empty(store.Released);

        clock.Advance(delay);
        await run.WaitAsync(Ct);

        Assert.Equal([notice], store.Released);
        Assert.Equal(HealthStatus.Healthy, (await health.CheckHealthAsync(new HealthCheckContext(), Ct)).Status);
    }

    [Fact]
    public async Task Every_parked_notice_of_an_enabled_module_is_released_once_whatever_the_order_of_their_equal_times()
    {
        var store = new FakeScheduledMessages(handleWhenDue: true);
        var enabled = Enumerable.Range(0, 250).Select(_ => store.Park(Enabled)).ToHashSet();
        var disabled = Enumerable.Range(0, 150).Select(_ => store.Park(Disabled)).ToHashSet();

        await Release(store, new RetryClock()).ReleaseAtStartupAsync(Ct).WaitAsync(Ct);

        Assert.Equal(store.Released.Count, store.Released.Distinct().Count());
        Assert.True(enabled.SetEquals(store.Released), $"Released {store.Released.Count} of {enabled.Count}, {store.Released.Count(id => !enabled.Contains(id))} of them not parked by an enabled module.");
        Assert.True(disabled.SetEquals(store.ParkedIds()));
    }

    [Fact]
    public async Task A_notice_an_older_revision_parks_again_is_released_again_until_it_is_handled()
    {
        var store = new FakeScheduledMessages(handleWhenDue: false);
        var notice = store.Park(Enabled);
        var clock = new RetryClock();
        var run = Release(store, clock).ReleaseAtStartupAsync(Ct);

        // The new revision released it; before it runs, the old one (with the module still off) takes it and parks it again.
        var delay = await WaitForRetryAsync(clock, run);
        Assert.Equal([notice], store.Released);
        store.ParkAgain(notice);
        clock.Advance(delay);

        // The next look releases it again; then the new revision handles it and the release ends.
        delay = await WaitForRetryAsync(clock, run);
        Assert.Equal([notice, notice], store.Released);
        store.Handle(notice);
        clock.Advance(delay);
        await run.WaitAsync(Ct);

        Assert.Empty(store.ScheduledIds());
    }

    [Fact]
    public void Readiness_shows_the_release_without_the_live_tag()
    {
        var check = factory.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations
            .Single(entry => entry.Name == DisabledModuleMessagesHealthCheck.Name);

        Assert.Equal(HealthStatus.Degraded, check.FailureStatus);
        Assert.DoesNotContain("live", check.Tags);
    }

    private static DisabledModuleMessageRelease Release(FakeScheduledMessages store, TimeProvider clock) =>
        new(() => store, () => "tests", type => type?.Contains(".Off.", StringComparison.Ordinal) == true, clock,
            NullLogger<DisabledModuleMessageRelease>.Instance);

    private static async Task<TimeSpan> WaitForRetryAsync(RetryClock clock, Task run)
    {
        var retry = clock.NextRetryAsync(Ct).AsTask();
        Assert.Same(retry, await Task.WhenAny(run, retry));
        return await retry;
    }

    /// <summary>
    /// Los mensajes programados como los guarda Wolverine: todos los estacionados con la misma hora, y cada consulta los devuelve
    /// en otro orden, como PostgreSQL con una clave que se repite y <c>offset</c>.
    /// </summary>
    private sealed class FakeScheduledMessages(bool handleWhenDue) : IScheduledMessages
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<Guid, (string Type, DateTimeOffset Time)> _scheduled = [];
        private readonly Random _order = new(12);
        private Exception? _failure;

        public List<Guid> Released { get; } = [];

        public Guid Park(string type)
        {
            var id = Guid.NewGuid();
            lock (_gate)
            {
                _scheduled[id] = (type, DisabledModuleMessageDeferral.ParkedUntil);
            }

            return id;
        }

        public void ParkAgain(Guid id)
        {
            lock (_gate)
            {
                _scheduled[id] = (_scheduled[id].Type, DisabledModuleMessageDeferral.ParkedUntil);
            }
        }

        public void Handle(Guid id)
        {
            lock (_gate)
            {
                _scheduled.Remove(id);
            }
        }

        public void FailNext(Exception failure) => _failure = failure;

        public Guid[] ParkedIds()
        {
            lock (_gate)
            {
                return [.. _scheduled.Where(entry => entry.Value.Time >= DisabledModuleMessageDeferral.ParkedUntil).Select(entry => entry.Key)];
            }
        }

        public Guid[] ScheduledIds()
        {
            lock (_gate)
            {
                return [.. _scheduled.Keys];
            }
        }

        public Task<ScheduledMessageResults> QueryAsync(ScheduledMessageQuery query, CancellationToken token)
        {
            ThrowIfFailing();
            lock (_gate)
            {
                var matches = _scheduled
                    .Where(entry => query.MessageType is null || entry.Value.Type == query.MessageType)
                    .Where(entry => query.ExecutionTimeFrom is not { } from || entry.Value.Time >= from)
                    .Where(entry => query.ExecutionTimeTo is not { } to || entry.Value.Time <= to)
                    .Where(entry => query.MessageIds is not { Length: > 0 } ids || ids.Contains(entry.Key))
                    .OrderBy(entry => entry.Value.Time)
                    .ThenBy(_ => _order.Next())
                    .ToList();
                return Task.FromResult(new ScheduledMessageResults
                {
                    TotalCount = matches.Count,
                    PageNumber = query.PageNumber,
                    Messages = [.. matches.Skip((query.PageNumber - 1) * query.PageSize).Take(query.PageSize)
                        .Select(entry => new ScheduledMessageSummary { Id = entry.Key, MessageType = entry.Value.Type, ScheduledTime = entry.Value.Time })],
                });
            }
        }

        public Task RescheduleAsync(Guid envelopeId, DateTimeOffset newExecutionTime, CancellationToken token)
        {
            ThrowIfFailing();
            lock (_gate)
            {
                Released.Add(envelopeId);
                if (handleWhenDue)
                {
                    _scheduled.Remove(envelopeId);
                }
                else if (_scheduled.TryGetValue(envelopeId, out var entry))
                {
                    _scheduled[envelopeId] = (entry.Type, newExecutionTime);
                }
            }

            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ScheduledMessageCount>> SummarizeAsync(string serviceName, CancellationToken token)
        {
            ThrowIfFailing();
            lock (_gate)
            {
                return Task.FromResult<IReadOnlyList<ScheduledMessageCount>>(
                [
                    .. _scheduled.GroupBy(entry => entry.Value.Type)
                        .Select(group => new ScheduledMessageCount(serviceName, group.Key, new Uri("postgresql://tests"), group.Count())),
                ]);
            }
        }

        public Task CancelAsync(ScheduledMessageQuery query, CancellationToken token) => throw new NotSupportedException();

        private void ThrowIfFailing()
        {
            if (Interlocked.Exchange(ref _failure, null) is { } failure)
            {
                throw failure;
            }
        }
    }

    private sealed class RetryClock : TimeProvider
    {
        private readonly FakeTimeProvider _clock = new();
        private readonly Channel<TimeSpan> _retries = Channel.CreateUnbounded<TimeSpan>();

        public void Advance(TimeSpan elapsed) => _clock.Advance(elapsed);

        public ValueTask<TimeSpan> NextRetryAsync(CancellationToken cancellationToken) => _retries.Reader.ReadAsync(cancellationToken);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = _clock.CreateTimer(callback, state, dueTime, period);
            _retries.Writer.TryWrite(dueTime);
            return timer;
        }
    }
}
