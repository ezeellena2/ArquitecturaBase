using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

public sealed class WhatsAppFlowRoundServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Round_runs_the_processor_and_stops_when_all_flow_operations_completed()
    {
        var host = new Host();

        Assert.Null(await host.Service.ProcessNextAsync(Ct));
        Assert.Equal(1, host.ProcessorCalls);
    }

    [Fact]
    public async Task Round_returns_zero_when_another_flow_operation_is_due_now_and_progress_was_made()
    {
        var host = new Host { NextCheckAtUtc = Host.Now.UtcDateTime.AddSeconds(-1), Progressed = true };

        Assert.Equal(TimeSpan.Zero, await host.Service.ProcessNextAsync(Ct));
        Assert.Equal(1, host.ProcessorCalls);
    }

    [Fact]
    public async Task Round_falls_back_to_thirty_seconds_instead_of_spinning_at_zero_when_a_due_flow_operation_could_not_be_reserved()
    {
        var host = new Host { NextCheckAtUtc = Host.Now.UtcDateTime.AddSeconds(-1), Progressed = false };

        Assert.Equal(TimeSpan.FromSeconds(30), await host.Service.ProcessNextAsync(Ct));
        Assert.Equal(1, host.ProcessorCalls);
    }

    [Fact]
    public async Task Round_returns_the_remaining_wait_for_the_next_flow_step()
    {
        var host = new Host { NextCheckAtUtc = Host.Now.UtcDateTime.AddSeconds(15) };

        Assert.Equal(TimeSpan.FromSeconds(15), await host.Service.ProcessNextAsync(Ct));
        Assert.Equal(1, host.ProcessorCalls);
    }

    [Fact]
    public async Task An_unexpected_exception_never_exposes_third_party_text_while_cancellation_propagates()
    {
        var failing = new Host { Failure = new TimeoutException("Meta API failed for ana@example.com") };
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => failing.Service.ProcessNextAsync(Ct));

        Assert.Contains(nameof(TimeoutException), exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("ana@example.com", exception.Message, StringComparison.Ordinal);
        Assert.Null(exception.InnerException);

        var canceled = new Host { Failure = new OperationCanceledException("canceled") };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled.Service.ProcessNextAsync(Ct));
    }

    private sealed class Host : IWhatsAppFlowProcessor, IWhatsAppFlowReader
    {
        public static readonly DateTimeOffset Now = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);

        public FakeTimeProvider Clock { get; } = new(Now);
        public int ProcessorCalls { get; private set; }
        public bool Progressed { get; set; } = true;
        public Exception? Failure { get; init; }
        public DateTime? NextCheckAtUtc { get; set; }
        public WhatsAppFlowRoundService Service => new(this, this, Clock);

        public Task<bool> ProcessNextAsync(Guid? operationId, CancellationToken cancellationToken)
        {
            Assert.Null(operationId);
            ProcessorCalls++;
            if (Failure is not null) throw Failure;
            return Task.FromResult(Progressed);
        }

        public Task<DateTime?> FindNextPublicationCheckAtAsync(CancellationToken cancellationToken) => Task.FromResult(NextCheckAtUtc);

        public Task<IReadOnlyList<Guid>> ListDueIdsAsync(DateTime nowUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<WhatsAppFlowOperationRow?> FindAsync(Guid neutralOperationId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<WhatsAppFlowDeprecationScheduleRow?> FindDeprecationScheduleAsync(Guid bindingId, DateTime nowUtc, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<WhatsAppFlowDeprecationScheduleRow>> ListDeprecationScheduleAsync(DateTime nowUtc, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<WhatsAppFlowDeprecationCandidateRow?> FindDeprecationAsync(Guid bindingId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> ExistsOpenVersionWorkAsync(Guid versionId, DateTime nowUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
