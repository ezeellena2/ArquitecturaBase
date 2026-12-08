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

public sealed class FormDocumentRereadRoundServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Round_runs_processor_and_returns_null_when_no_reread_remains()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 8, 3, 0, 0, TimeSpan.Zero));
        var fixture = new FormDocumentProposalFixture { NextRereadAtUtc = null };
        var processor = new FakeRereadProcessor();
        var service = new FormDocumentRereadRoundService(processor, fixture, clock);

        var next = await service.ProcessNextAsync(Ct);

        Assert.Null(next);
        Assert.Equal(1, processor.Calls);
    }

    [Fact]
    public async Task Round_returns_zero_when_another_batch_is_already_due_after_progress_and_backs_off_when_stalled()
    {
        var now = new DateTimeOffset(2026, 12, 8, 3, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        var fixture = new FormDocumentProposalFixture { NextRereadAtUtc = now.UtcDateTime };
        var processor = new FakeRereadProcessor { Progressed = true };
        var service = new FormDocumentRereadRoundService(processor, fixture, clock);

        Assert.Equal(TimeSpan.Zero, await service.ProcessNextAsync(Ct));

        processor.Progressed = false;
        Assert.Equal(TimeSpan.FromSeconds(30), await service.ProcessNextAsync(Ct));

        fixture.NextRereadAtUtc = now.UtcDateTime.AddMinutes(2);
        Assert.Equal(TimeSpan.FromMinutes(2), await service.ProcessNextAsync(Ct));
    }

    [Theory]
    [InlineData("forms-documents", 1)]
    [InlineData("whatsapp-assistant", 0)]
    [InlineData("home", 0)]
    public async Task Assistant_completion_signal_wakes_document_reread_only_for_forms_documents_channel(string channelId, int expected)
    {
        var unitOfWork = new FakeUnitOfWork();
        var outbox = new FakeMessageOutbox(unitOfWork);
        var services = new ServiceCollection()
            .AddScoped<IMessageOutbox>(_ => outbox)
            .AddApplication()
            .AddBusinessFormsApplication();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            foreach (var signal in scope.ServiceProvider.GetServices<IAssistantOperationCompletionSignal>())
            {
                await signal.NotifyAsync(channelId, Guid.NewGuid(), Guid.NewGuid(), ct);
            }

            return Result.Success();
        }, CommitPolicy.OnSuccess, Ct);

        Assert.Equal(expected, outbox.Published.OfType<FormDocumentRereadsPending>().Count());
    }

    [Fact]
    public async Task An_unexpected_exception_never_exposes_third_party_text_while_cancellation_propagates()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 8, 3, 0, 0, TimeSpan.Zero));
        var fixture = new FormDocumentProposalFixture();
        var failing = new FormDocumentRereadRoundService(
            new FakeRereadProcessor { Failure = new TimeoutException("Npgsql failed for ana@example.com") }, fixture, clock);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => failing.ProcessNextAsync(Ct));

        Assert.Contains(nameof(TimeoutException), exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("ana@example.com", exception.Message, StringComparison.Ordinal);
        Assert.Null(exception.InnerException);

        var canceled = new FormDocumentRereadRoundService(
            new FakeRereadProcessor { Failure = new OperationCanceledException("canceled") }, fixture, clock);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled.ProcessNextAsync(Ct));
    }

    private sealed class FakeRereadProcessor : IFormDocumentRereadProcessor
    {
        public bool Progressed { get; set; } = true;
        public Exception? Failure { get; init; }
        public int Calls { get; private set; }

        public Task<bool> ProcessDueAsync(CancellationToken cancellationToken)
        {
            Calls++;
            if (Failure is not null) throw Failure;
            return Task.FromResult(Progressed);
        }
    }
}
