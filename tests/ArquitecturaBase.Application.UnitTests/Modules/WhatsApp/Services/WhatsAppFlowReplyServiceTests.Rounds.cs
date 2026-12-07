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

        Assert.Null(await fixture.Service.ProcessPendingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_round_that_settles_every_reply_asks_for_no_other()
    {
        var fixture = new Fixture();
        fixture.AddReply("wamid.settled", fixture.ValidAnswers("válido"));

        Assert.Null(await fixture.Service.ProcessPendingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_round_that_leaves_a_reply_pending_asks_for_another_one_later()
    {
        var fixture = new Fixture();
        fixture.ProjectionProtector.ReadFailure = new JsonException("unknown member");
        fixture.AddReply("wamid.later", fixture.ValidAnswers("válido"));

        Assert.Equal(WhatsAppFlowReplyService.RetryDelay, await fixture.Service.ProcessPendingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_full_batch_with_more_behind_it_asks_for_another_round_at_once()
    {
        var fixture = new Fixture();
        for (var reply = 0; reply <= WhatsAppFlowReplyService.BatchSize; reply++)
        {
            fixture.AddReply($"wamid.batch-{reply}", fixture.ValidAnswers("válido"));
        }

        Assert.Equal(TimeSpan.Zero, await fixture.Service.ProcessPendingAsync(CancellationToken.None));
    }
}
