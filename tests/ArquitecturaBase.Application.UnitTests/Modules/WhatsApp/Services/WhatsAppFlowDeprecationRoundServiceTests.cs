using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

public sealed class WhatsAppFlowDeprecationRoundServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Active_versions_do_not_schedule_any_deprecation_round()
    {
        var host = new Host();
        host.Schedule.Add(new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Host.Now.UtcDateTime, null, null, null, false));

        Assert.Null(await host.Service.ProcessNextAsync(Ct));
        Assert.Equal(0, host.ProcessorCalls);
        Assert.Equal(1, host.ScheduleReads);
    }

    [Fact]
    public async Task An_unused_binding_due_now_without_open_work_asks_for_an_immediate_round_after_progress_and_backs_off_when_stalled()
    {
        var host = new Host { Progressed = true };
        var definitionId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        host.Unused.Add(new(definitionId, versionId));
        host.Schedule.Add(new(Guid.NewGuid(), definitionId, versionId, Host.Now.UtcDateTime, null, null, null, false));

        Assert.Equal(TimeSpan.Zero, await host.Service.ProcessNextAsync(Ct));
        Assert.Equal(1, host.ScheduleReads);

        host.Progressed = false;
        Assert.Equal(TimeSpan.FromSeconds(30), await host.Service.ProcessNextAsync(Ct));
        Assert.Equal(2, host.ScheduleReads);
    }

    [Fact]
    public async Task An_unused_binding_with_an_open_session_schedules_the_round_for_the_session_expiry()
    {
        var host = new Host();
        var definitionId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var expiresAtUtc = Host.Now.UtcDateTime.AddMinutes(25);
        host.Unused.Add(new(definitionId, versionId));
        host.Schedule.Add(new(Guid.NewGuid(), definitionId, versionId, Host.Now.UtcDateTime, null, null, expiresAtUtc, false));

        Assert.Equal(TimeSpan.FromMinutes(25), await host.Service.ProcessNextAsync(Ct));
    }

    [Fact]
    public async Task An_unused_binding_waiting_on_retry_or_lease_schedules_for_the_earliest_eligible_instant()
    {
        var host = new Host();
        var definitionId = Guid.NewGuid();
        var firstVersion = Guid.NewGuid();
        var secondVersion = Guid.NewGuid();
        host.Unused.Add(new(definitionId, firstVersion));
        host.Unused.Add(new(definitionId, secondVersion));
        host.Schedule.Add(new(Guid.NewGuid(), definitionId, firstVersion, Host.Now.UtcDateTime, null, Host.Now.UtcDateTime.AddMinutes(15), null, false));
        host.Schedule.Add(new(Guid.NewGuid(), definitionId, secondVersion, Host.Now.UtcDateTime, Host.Now.UtcDateTime.AddMinutes(2),
            Host.Now.UtcDateTime.AddMinutes(5), Host.Now.UtcDateTime.AddMinutes(8), false));

        Assert.Equal(TimeSpan.FromMinutes(8), await host.Service.ProcessNextAsync(Ct));
    }

    [Fact]
    public async Task An_unused_binding_blocked_only_by_a_pending_reply_waits_for_the_reply_completion_notice()
    {
        var host = new Host();
        var definitionId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        host.Unused.Add(new(definitionId, versionId));
        host.Schedule.Add(new(Guid.NewGuid(), definitionId, versionId, Host.Now.UtcDateTime, null, null, Host.Now.UtcDateTime.AddMinutes(-1), true));

        Assert.Null(await host.Service.ProcessNextAsync(Ct));
    }

    [Fact]
    public async Task An_unexpected_exception_never_exposes_third_party_text_while_cancellation_propagates()
    {
        var definitionId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var failing = new Host { Failure = new TimeoutException("Meta API failed for ana@example.com") };
        failing.Unused.Add(new(definitionId, versionId));
        failing.Schedule.Add(new(Guid.NewGuid(), definitionId, versionId, Host.Now.UtcDateTime, null, null, null, false));
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => failing.Service.ProcessNextAsync(Ct));

        Assert.Contains(nameof(TimeoutException), exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("ana@example.com", exception.Message, StringComparison.Ordinal);
        Assert.Null(exception.InnerException);

        var canceled = new Host { Failure = new OperationCanceledException("canceled") };
        canceled.Unused.Add(new(definitionId, versionId));
        canceled.Schedule.Add(new(Guid.NewGuid(), definitionId, versionId, Host.Now.UtcDateTime, null, null, null, false));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled.Service.ProcessNextAsync(Ct));
    }

    private sealed class Host : IWhatsAppFlowDeprecationProcessor, IWhatsAppFlowReader, IStructuredFormRetirementSource
    {
        public static readonly DateTimeOffset Now = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);

        public FakeTimeProvider Clock { get; } = new(Now);
        public bool Progressed { get; set; } = true;
        public Exception? Failure { get; init; }
        public int ProcessorCalls { get; private set; }
        public int ScheduleReads { get; private set; }
        public List<WhatsAppFlowDeprecationScheduleRow> Schedule { get; } = [];
        public HashSet<StructuredFormVersionReference> Unused { get; } = [];
        public WhatsAppFlowDeprecationRoundService Service => new(this, this, this, Clock);

        public Task<bool> ProcessNextAsync(Guid? bindingId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Guid?> ProcessCandidatesAsync(IReadOnlyList<Guid> candidateBindingIds, CancellationToken cancellationToken)
        {
            Assert.NotEmpty(candidateBindingIds);
            ProcessorCalls++;
            if (Failure is not null) throw Failure;
            return Task.FromResult<Guid?>(Progressed ? candidateBindingIds[0] : null);
        }

        public Task<IReadOnlyList<WhatsAppFlowDeprecationScheduleRow>> ListDeprecationScheduleAsync(DateTime nowUtc, CancellationToken cancellationToken)
        {
            ScheduleReads++;
            return Task.FromResult<IReadOnlyList<WhatsAppFlowDeprecationScheduleRow>>(Schedule);
        }

        public Task<WhatsAppFlowDeprecationScheduleRow?> FindDeprecationScheduleAsync(Guid bindingId, DateTime nowUtc, CancellationToken cancellationToken) =>
            Task.FromResult(Schedule.SingleOrDefault(row => row.BindingId == bindingId));

        public Task LockSelectionAsync(Guid definitionId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<StructuredFormVersionReference>> ListUnusedAsync(
            IReadOnlyCollection<StructuredFormVersionReference> candidates,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<StructuredFormVersionReference>>([.. candidates.Where(Unused.Contains)]);

        public Task<IReadOnlyList<Guid>> ListDueIdsAsync(DateTime nowUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<DateTime?> FindNextPublicationCheckAtAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<WhatsAppFlowOperationRow?> FindAsync(Guid neutralOperationId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<WhatsAppFlowDeprecationCandidateRow?> FindDeprecationAsync(Guid bindingId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> ExistsOpenVersionWorkAsync(Guid versionId, DateTime nowUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
