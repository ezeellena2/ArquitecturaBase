using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms.Services;

public sealed class FormActionRoundServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Round_runs_processor_and_returns_null_when_nothing_remains_due()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 8, 3, 0, 0, TimeSpan.Zero));
        var runs = new MemoryFormActionRuns { NextDueAtUtc = null };
        var processor = new FakeFormActionProcessor();
        var service = new FormActionRoundService(processor, runs, clock);

        var next = await service.ProcessNextAsync(Ct);

        Assert.Null(next);
        Assert.Equal([null], processor.Calls);
    }

    [Fact]
    public async Task Round_returns_zero_when_a_dependent_run_is_already_due_now_and_progress_was_made()
    {
        var now = new DateTimeOffset(2026, 12, 8, 3, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        var runs = new MemoryFormActionRuns { NextDueAtUtc = now.UtcDateTime.AddSeconds(-1) };
        var processor = new FakeFormActionProcessor { Progressed = true };
        var service = new FormActionRoundService(processor, runs, clock);

        var next = await service.ProcessNextAsync(Ct);

        Assert.Equal(TimeSpan.Zero, next);
    }

    [Fact]
    public async Task Round_falls_back_to_thirty_seconds_instead_of_spinning_at_zero_when_a_due_run_could_not_be_reserved()
    {
        var now = new DateTimeOffset(2026, 12, 8, 3, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        var runs = new MemoryFormActionRuns { NextDueAtUtc = now.UtcDateTime.AddSeconds(-1) };
        var processor = new FakeFormActionProcessor { Progressed = false };
        var service = new FormActionRoundService(processor, runs, clock);

        var next = await service.ProcessNextAsync(Ct);

        Assert.Equal(TimeSpan.FromSeconds(30), next);
    }

    [Fact]
    public async Task Round_returns_positive_delay_for_scheduled_consultation()
    {
        var now = new DateTimeOffset(2026, 12, 8, 3, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        var runs = new MemoryFormActionRuns { NextDueAtUtc = now.UtcDateTime.AddSeconds(15) };
        var processor = new FakeFormActionProcessor();
        var service = new FormActionRoundService(processor, runs, clock);

        var next = await service.ProcessNextAsync(Ct);

        Assert.Equal(TimeSpan.FromSeconds(15), next);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Neutral_action_signal_publishes_pending_notice_in_active_unit_of_work(bool moduleFirst)
    {
        var unitOfWork = new FakeUnitOfWork();
        var outbox = new FakeMessageOutbox(unitOfWork);
        var services = new ServiceCollection().AddScoped<IMessageOutbox>(_ => outbox);
        if (moduleFirst)
        {
            services.AddBusinessFormsApplication().AddApplication();
        }
        else
        {
            services.AddApplication().AddBusinessFormsApplication();
        }

        services.AddBusinessFormsApplication();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        await unitOfWork.ExecuteInTransactionAsync(_ =>
        {
            foreach (var signal in scope.ServiceProvider.GetServices<IStructuredRecordActionSignal>())
            {
                signal.NotifyUpdated(Guid.NewGuid());
            }

            return Task.FromResult(Result.Success());
        }, CommitPolicy.OnSuccess, Ct);

        Assert.Equal([new FormActionsPending()], outbox.Published.OfType<FormActionsPending>());
    }

    [Fact]
    public async Task An_unexpected_exception_never_exposes_third_party_text_while_cancellation_propagates()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 8, 3, 0, 0, TimeSpan.Zero));
        var runs = new MemoryFormActionRuns();
        var failing = new FormActionRoundService(
            new FakeFormActionProcessor { Failure = new TimeoutException("Npgsql failed for ana@example.com") }, runs, clock);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => failing.ProcessNextAsync(Ct));

        Assert.Contains(nameof(TimeoutException), exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("ana@example.com", exception.Message, StringComparison.Ordinal);
        Assert.Null(exception.InnerException);

        var canceled = new FormActionRoundService(
            new FakeFormActionProcessor { Failure = new OperationCanceledException("canceled") }, runs, clock);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled.ProcessNextAsync(Ct));
    }

    private sealed class FakeFormActionProcessor : IFormActionProcessor
    {
        public bool Progressed { get; set; } = true;
        public Exception? Failure { get; init; }
        public List<Guid?> Calls { get; } = [];

        public Task<bool> ProcessNextAsync(Guid? runId, CancellationToken cancellationToken)
        {
            Calls.Add(runId);
            if (Failure is not null) throw Failure;
            return Task.FromResult(Progressed);
        }
    }
}
