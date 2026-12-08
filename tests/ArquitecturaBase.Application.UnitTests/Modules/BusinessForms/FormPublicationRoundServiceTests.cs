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
    public async Task Round_returns_zero_when_another_operation_is_due_now()
    {
        var host = new Host { NextCheckAtUtc = Host.Now.UtcDateTime };

        Assert.Equal(TimeSpan.Zero, await host.Service.ProcessNextAsync(null, Ct));
        Assert.Equal(1, host.ProcessorCalls);
    }

    [Fact]
    public async Task Round_returns_the_remaining_wait_when_the_next_open_operation_is_scheduled_later()
    {
        var host = new Host { NextCheckAtUtc = Host.Now.UtcDateTime.AddSeconds(45) };

        Assert.Equal(TimeSpan.FromSeconds(45), await host.Service.ProcessNextAsync(null, Ct));
        Assert.Equal(1, host.ProcessorCalls);
    }

    private sealed class Host : IFormPublicationProcessor, IFormPublicationReader
    {
        public static readonly DateTimeOffset Now = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);

        public FakeTimeProvider Clock { get; } = new(Now);
        public int ProcessorCalls { get; private set; }
        public Guid? LastOperationId { get; private set; }
        public bool LastChannelSignaled { get; private set; }
        public DateTime? NextCheckAtUtc { get; set; }
        public FormPublicationRoundService Service => new(this, this, Clock);

        public Task ProcessNextAsync(Guid? operationId, CancellationToken cancellationToken, bool channelSignaled = false)
        {
            ProcessorCalls++;
            LastOperationId = operationId;
            LastChannelSignaled = channelSignaled;
            return Task.CompletedTask;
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
