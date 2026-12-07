using ArquitecturaBase.Application.Common.Exceptions;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>
/// El webhook valida la firma, guarda el lote en una unidad de trabajo y, si otro guardó parte a la vez, lo vuelve a guardar en una
/// nueva. Los avisos que despiertan a quien procesa lo guardado van con el guardado (ADR 0039, WhatsAppWebhookPersistenceTests).
/// </summary>
public sealed class WhatsAppWebhookServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime Now = new(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(WhatsAppMessageKind.Text)]
    [InlineData(WhatsAppMessageKind.FlowReply)]
    public async Task A_signed_batch_is_saved_in_one_unit_of_work(WhatsAppMessageKind kind)
    {
        var fixture = new WhatsAppWebhookFixture { Batch = Batch(kind) };

        Assert.True(await fixture.ReceiveAsync(Ct));

        Assert.Equal(["commit"], fixture.Events);
        Assert.Equal(1, fixture.SuccessfulCommits);
        Assert.Equal(CommitPolicy.OnSuccess, fixture.UnitOfWork.LastPolicy);
        Assert.Equal(0, fixture.RetryCalls);
    }

    [Fact]
    public async Task A_batch_that_collides_with_another_is_saved_again_in_a_fresh_unit_of_work()
    {
        var fixture = new WhatsAppWebhookFixture { Batch = Batch(WhatsAppMessageKind.FlowReply) };
        fixture.UnitOfWork.CommitFailure = new UniqueConstraintViolationException();

        Assert.True(await fixture.ReceiveAsync(Ct));

        Assert.Equal(["commit"], fixture.Events);
        Assert.Equal(1, fixture.UnitOfWork.Rollbacks);
        Assert.Equal(1, fixture.RetryCalls);
        Assert.Equal(1, fixture.RetryUnitOfWork.Transactions);
        Assert.Equal(1, fixture.RetryUnitOfWork.Commits);
        Assert.Equal(CommitPolicy.OnSuccess, fixture.RetryUnitOfWork.LastPolicy);
        Assert.Equal(1, fixture.SuccessfulCommits);
    }

    [Fact]
    public async Task An_invalid_signature_is_neither_read_nor_saved()
    {
        var fixture = new WhatsAppWebhookFixture
        { Batch = Batch(WhatsAppMessageKind.FlowReply), SignatureValid = false };

        Assert.False(await fixture.ReceiveAsync(Ct));

        Assert.Empty(fixture.Events);
        Assert.Equal(0, fixture.ReadCalls);
        Assert.Equal(0, fixture.PersistCalls);
        Assert.Equal(0, fixture.RetryCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failed_primary_or_retry_commit_reaches_the_caller(bool retry)
    {
        var fixture = new WhatsAppWebhookFixture { Batch = Batch(WhatsAppMessageKind.FlowReply) };
        var failure = new InvalidOperationException("Simulated commit failure.");
        fixture.UnitOfWork.CommitFailure = retry ? new UniqueConstraintViolationException() : failure;
        if (retry) fixture.RetryUnitOfWork.CommitFailure = failure;

        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.ReceiveAsync(Ct)));

        Assert.Empty(fixture.Events);
        Assert.Equal(0, fixture.SuccessfulCommits);
        Assert.Equal(1, fixture.UnitOfWork.Rollbacks);
        Assert.Equal(retry ? 1 : 0, fixture.RetryCalls);
        Assert.Equal(retry ? 1 : 0, fixture.RetryUnitOfWork.Rollbacks);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_webhook_without_messages_saves_only_its_statuses(bool hasStatus)
    {
        var fixture = new WhatsAppWebhookFixture
        {
            Batch = hasStatus ? new([], [new WhatsAppWebhookStatus("wamid.status", WhatsAppMessageStatus.Delivered, Now, null)])
                : WhatsAppWebhookBatch.Empty,
        };

        Assert.True(await fixture.ReceiveAsync(Ct));

        Assert.Equal(hasStatus ? ["commit"] : [], fixture.Events);
        Assert.Equal(hasStatus ? 1 : 0, fixture.SuccessfulCommits);
        Assert.Equal(0, fixture.RetryCalls);
    }

    private static WhatsAppWebhookBatch Batch(WhatsAppMessageKind kind) => new(
        [new WhatsAppWebhookMessage("wamid.signal-test", new WhatsAppWebhookContact("5493415550000", null, "Ana"),
            kind, kind == WhatsAppMessageKind.Text ? "Hola" : null, null, Now,
            kind == WhatsAppMessageKind.FlowReply ? "{}" : null)], []);
}
