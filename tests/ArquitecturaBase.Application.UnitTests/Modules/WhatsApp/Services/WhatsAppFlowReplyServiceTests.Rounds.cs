using System.Text.Json;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>
/// ADR 0039: sin un bucle que vuelva a pasar, cada vuelta dice si hace falta otra, y el handler de Wolverine la programa.
/// Lo que quedó pendiente después de fallar se mira de nuevo más tarde; un lote lleno sigue enseguida.
/// </summary>
public sealed partial class WhatsAppFlowReplyServiceTests
{
    [Fact]
    public async Task A_round_without_pending_replies_asks_for_no_other()
    {
        var fixture = new Fixture();

        Assert.Null(await fixture.Rounds.ProcessPendingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_round_that_settles_every_reply_asks_for_no_other()
    {
        var fixture = new Fixture();
        fixture.AddReply("wamid.settled", fixture.ValidAnswers("válido"));

        Assert.Null(await fixture.Rounds.ProcessPendingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_round_that_leaves_a_reply_pending_asks_for_another_one_later()
    {
        var fixture = new Fixture();
        fixture.ProjectionProtector.ReadFailure = new JsonException("unknown member");
        fixture.AddReply("wamid.later", fixture.ValidAnswers("válido"));

        Assert.Equal(WhatsAppFlowReplyRoundService.RetryDelay, await fixture.Rounds.ProcessPendingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_round_comes_back_when_the_next_retry_of_a_failing_reply_is_due()
    {
        var fixture = new Fixture();
        fixture.ProjectionProtector.ReadFailure = new JsonException("unknown member");
        fixture.AddReply("wamid.escalates", fixture.ValidAnswers("válido"));

        Assert.Equal(TimeSpan.FromSeconds(30), await fixture.Rounds.ProcessPendingAsync(CancellationToken.None));
        fixture.Clock.Advance(TimeSpan.FromSeconds(30));

        // H11: the second failure waits until 90 s after the first one.
        Assert.Equal(TimeSpan.FromSeconds(60), await fixture.Rounds.ProcessPendingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_round_with_nothing_due_asks_for_the_reply_that_waits_for_its_retry()
    {
        var fixture = new Fixture();
        fixture.ProjectionProtector.ReadFailure = new JsonException("unknown member");
        fixture.AddReply("wamid.waiting", fixture.ValidAnswers("válido"));
        await fixture.Rounds.ProcessPendingAsync(CancellationToken.None);
        fixture.Clock.Advance(TimeSpan.FromSeconds(10));

        // Another notice (someone else's reply, or the startup) comes before the retry: the round still comes back on time.
        Assert.Equal(TimeSpan.FromSeconds(20), await fixture.Rounds.ProcessPendingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_reply_saved_during_a_round_is_looked_at_again_after_the_retry_delay_not_at_once()
    {
        var fixture = new Fixture(media: true);
        fixture.Media.OnDownload = _ =>
        {
            if (fixture.Media.DownloadCount == 1) fixture.AddFileReply("wamid.during-the-round");
        };
        fixture.AddFileReply("wamid.before-the-round");

        // Its own notice brings it: a round that was not full does not loop at once for what is still due.
        Assert.Equal(WhatsAppFlowReplyRoundService.RetryDelay, await fixture.Rounds.ProcessPendingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_full_batch_with_more_behind_it_asks_for_another_round_at_once()
    {
        var fixture = new Fixture();
        for (var reply = 0; reply <= WhatsAppFlowReplyService.BatchSize; reply++)
        {
            fixture.AddReply($"wamid.batch-{reply}", fixture.ValidAnswers("válido"));
        }

        Assert.Equal(TimeSpan.Zero, await fixture.Rounds.ProcessPendingAsync(CancellationToken.None));
    }
}
