using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

public sealed class FormPublicationRoundServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Round_runs_the_processor_and_stops_when_no_open_operation_remains()
    {
        var host = new Host();

        Assert.Null(await host.Service.ProcessNextAsync(null, Ct));
        Assert.Equal(1, host.ProcessorCalls);
        Assert.Null(host.LastOperationId);
        Assert.False(host.LastChannelSignaled);
    }

    [Fact]
    public async Task Round_forwards_a_channel_signaled_operation_id_to_wake_it_immediately()
    {
        var operationId = Guid.NewGuid();
        var host = new Host();

        Assert.Null(await host.Service.ProcessNextAsync(operationId, Ct));
        Assert.Equal(1, host.ProcessorCalls);
        Assert.Equal(operationId, host.LastOperationId);
        Assert.True(host.LastChannelSignaled);
    }

    [Fact]
    public async Task Round_returns_zero_when_another_operation_is_due_now_and_the_processor_progressed()
    {
        var host = new Host { NextCheckAtUtc = Host.Now.UtcDateTime, Progressed = true };

        Assert.Equal(TimeSpan.Zero, await host.Service.ProcessNextAsync(null, Ct));
        Assert.Equal(1, host.ProcessorCalls);
    }

    [Fact]
    public async Task Round_falls_back_to_thirty_seconds_instead_of_spinning_at_zero_when_a_due_operation_could_not_be_reserved()
    {
        var host = new Host { NextCheckAtUtc = Host.Now.UtcDateTime, Progressed = false };

        Assert.Equal(TimeSpan.FromSeconds(30), await host.Service.ProcessNextAsync(null, Ct));
        Assert.Equal(1, host.ProcessorCalls);
    }

    [Fact]
    public async Task Round_returns_the_remaining_wait_when_the_next_open_operation_is_scheduled_later()
    {
        var host = new Host { NextCheckAtUtc = Host.Now.UtcDateTime.AddSeconds(45) };

        Assert.Equal(TimeSpan.FromSeconds(45), await host.Service.ProcessNextAsync(null, Ct));
        Assert.Equal(1, host.ProcessorCalls);
    }

    [Fact]
    public async Task An_unexpected_exception_never_exposes_third_party_text_while_cancellation_propagates()
    {
        var failing = new Host { Failure = new TimeoutException("Npgsql failed for ana@example.com") };
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => failing.Service.ProcessNextAsync(null, Ct));

        Assert.Contains(nameof(TimeoutException), exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("ana@example.com", exception.Message, StringComparison.Ordinal);
        Assert.Null(exception.InnerException);

        var canceled = new Host { Failure = new OperationCanceledException("canceled") };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled.Service.ProcessNextAsync(null, Ct));
    }

    private sealed class Host : IFormPublicationProcessor, IFormPublicationReader
    {
        public static readonly DateTimeOffset Now = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);

        public FakeTimeProvider Clock { get; } = new(Now);
        public int ProcessorCalls { get; private set; }
        public Guid? LastOperationId { get; private set; }
        public bool LastChannelSignaled { get; private set; }
        public bool Progressed { get; set; } = true;
        public Exception? Failure { get; init; }
        public DateTime? NextCheckAtUtc { get; set; }
        public FormPublicationRoundService Service => new(this, this, Clock);

        public Task<bool> ProcessNextAsync(Guid? operationId, CancellationToken cancellationToken, bool channelSignaled = false)
        {
            ProcessorCalls++;
            if (Failure is not null) throw Failure;
            LastOperationId = operationId;
            LastChannelSignaled = channelSignaled;
            return Task.FromResult(Progressed);
        }

        public Task<DateTime?> FindNextCheckAtAsync(CancellationToken cancellationToken) => Task.FromResult(NextCheckAtUtc);

        public Task<FormPublicationStatusResponse?> FindOperationAsync(Guid definitionId, Guid actor, Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<Guid>> ListDueIdsAsync(DateTime nowUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FormPublicationStoredRow?> FindStoredAsync(Guid operationId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FormPublicationStoredRow?> FindVersionAsync(Guid definitionId, Guid versionId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FormPublicationStoredRow?> FindActiveVersionAsync(Guid definitionId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> ExistsOpenOperationAsync(Guid definitionId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<int> CountVersionsAsync(Guid definitionId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
