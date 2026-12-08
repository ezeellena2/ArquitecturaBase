using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

public sealed class HelpdeskDispatchRoundServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Round_drains_due_work_and_returns_null_when_nothing_remains()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        var processor = new ProbeProcessor();
        var reader = new ProbeQueueReader();
        var service = new HelpdeskDispatchRoundService(processor, reader, clock);

        var delay = await service.RunAsync(null, Ct);

        Assert.Null(delay);
        Assert.Equal(["due"], processor.Calls);
        Assert.Equal(HelpdeskClassificationRequestPolicy.Wait, reader.LastClassificationWait);
    }

    [Fact]
    public async Task Classified_notice_dispatches_its_request_first_and_schedules_the_one_minute_classification_timeout_without_three_second_polling()
    {
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        var classifiedId = Guid.CreateVersion7();
        var processor = new ProbeProcessor();
        var reader = new ProbeQueueReader { NextDueAt = now.UtcDateTime.Add(HelpdeskClassificationRequestPolicy.Wait) };
        var service = new HelpdeskDispatchRoundService(processor, reader, clock);

        var delay = await service.RunAsync(classifiedId, Ct);

        Assert.Equal(TimeSpan.FromMinutes(1), delay);
        Assert.Equal([$"classified:{classifiedId:D}", "due"], processor.Calls);
    }

    [Fact]
    public async Task Past_due_remainder_uses_fallback_backoff_instead_of_spinning()
    {
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        var processor = new ProbeProcessor();
        var reader = new ProbeQueueReader { NextDueAt = now.UtcDateTime };
        var service = new HelpdeskDispatchRoundService(processor, reader, clock);

        var delay = await service.RunAsync(null, Ct);

        Assert.Equal(TimeSpan.FromSeconds(30), delay);
    }

    [Fact]
    public async Task Completion_signal_publishes_classified_request_notice_in_closing_unit_of_work_and_ignores_other_channels()
    {
        var uow = new FakeUnitOfWork();
        var outbox = new FakeMessageOutbox(uow);
        var signal = new HelpdeskAssistantOperationCompletionSignal(outbox);
        var requestId = Guid.CreateVersion7();

        await uow.ExecuteInTransactionAsync(async ct =>
        {
            await signal.NotifyAsync("whatsapp-assistant", Guid.CreateVersion7(), requestId, ct);
            await signal.NotifyAsync(HelpdeskClassificationRequestPolicy.ChannelId, Guid.CreateVersion7(), requestId, ct);
            return Result.Success();
        }, CommitPolicy.OnSuccess, Ct);

        var published = Assert.Single(outbox.Published);
        Assert.Equal(new HelpdeskDispatchesPending(requestId), published);
    }

    [Fact]
    public async Task An_unexpected_exception_never_exposes_third_party_text_while_cancellation_propagates()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        var reader = new ProbeQueueReader();
        var failing = new HelpdeskDispatchRoundService(
            new ProbeProcessor { Failure = new TimeoutException("Jira failed for ana@example.com") }, reader, clock);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => failing.RunAsync(null, Ct));

        Assert.Contains(nameof(TimeoutException), exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("ana@example.com", exception.Message, StringComparison.Ordinal);
        Assert.Null(exception.InnerException);

        var canceled = new HelpdeskDispatchRoundService(
            new ProbeProcessor { Failure = new OperationCanceledException("canceled") }, reader, clock);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled.RunAsync(null, Ct));
    }

    private sealed class ProbeProcessor : IHelpdeskDispatchProcessor
    {
        public Exception? Failure { get; init; }
        public List<string> Calls { get; } = [];

        public Task DispatchClassifiedAsync(Guid requestId, CancellationToken cancellationToken)
        {
            Calls.Add($"classified:{requestId:D}");
            if (Failure is not null) throw Failure;
            return Task.CompletedTask;
        }

        public Task ProcessDueAsync(CancellationToken cancellationToken)
        {
            Calls.Add("due");
            if (Failure is not null) throw Failure;
            return Task.CompletedTask;
        }
    }

    private sealed class ProbeQueueReader : IHelpdeskDispatchQueueReader
    {
        public DateTime? NextDueAt { get; set; }

        public TimeSpan LastClassificationWait { get; private set; }

        public Task<DateTime?> FindNextDueAtAsync(TimeSpan classificationWait, CancellationToken cancellationToken)
        {
            LastClassificationWait = classificationWait;
            return Task.FromResult(NextDueAt);
        }
    }
}
