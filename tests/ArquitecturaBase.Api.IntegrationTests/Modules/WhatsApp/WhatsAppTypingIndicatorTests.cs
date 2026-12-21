using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>
/// AB-437: the inbound round shows «escribiendo…» on the person's message when the dispatch asks for it, while the engine prepares the
/// answer. Meta keeps it 25 s: a turn still waiting for the engine at 20 s shows it once more, read once from the reference and without
/// polling. A failure is logged without the wamid and never holds the answer back (ADR 0018). The steps run with doubles, without Docker.
/// </summary>
public sealed class WhatsAppTypingIndicatorTests
{
    private const string WaMessageId = "wamid.fictitious-typing-0123456789";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_turn_that_asks_for_it_shows_typing_on_the_persons_message_while_the_engine_works()
    {
        await using var host = new WhatsAppAssistantInboundFixture { TypingMessageId = WaMessageId };

        await host.Processor.RunContactAsync(host.ContactId, Ct);

        Assert.Equal([WaMessageId], host.TypingClient.Shown);
        Assert.Equal(["access", "prepare", "get", "submit", "get", "complete"], host.Events);
    }

    [Fact]
    public async Task A_turn_that_does_not_ask_for_it_shows_nothing()
    {
        await using var host = new WhatsAppAssistantInboundFixture();

        await host.Processor.RunContactAsync(host.ContactId, Ct);
        host.Clock.Advance(WhatsAppTypingIndicator.RenewAfter);
        await host.Typing.RenewalAsync(host.Work.RequestId);

        Assert.Empty(host.TypingClient.Shown);
    }

    [Fact]
    public async Task A_turn_still_waiting_for_the_engine_shows_typing_once_more_before_Meta_takes_it_off()
    {
        await using var host = new WhatsAppAssistantInboundFixture { TypingMessageId = WaMessageId };
        await host.Processor.RunContactAsync(host.ContactId, Ct);

        host.Clock.Advance(WhatsAppTypingIndicator.RenewAfter - TimeSpan.FromSeconds(1));
        Assert.Single(host.TypingClient.Shown);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.Typing.RenewalAsync(host.Work.RequestId);
        host.Clock.Advance(TimeSpan.FromMinutes(5));
        await host.Typing.RenewalAsync(host.Work.RequestId);

        Assert.True(WhatsAppTypingIndicator.RenewAfter < TimeSpan.FromSeconds(25));
        Assert.Equal([WaMessageId, WaMessageId], host.TypingClient.Shown);
    }

    [Theory]
    [InlineData(WhatsAppAssistantRequestState.Ready)]
    [InlineData(WhatsAppAssistantRequestState.Sent)]
    [InlineData(WhatsAppAssistantRequestState.NoReply)]
    [InlineData(WhatsAppAssistantRequestState.Blocked)]
    public async Task A_turn_already_closed_at_twenty_seconds_does_not_show_typing_again(WhatsAppAssistantRequestState state)
    {
        await using var host = new WhatsAppAssistantInboundFixture { TypingMessageId = WaMessageId };
        await host.Processor.RunContactAsync(host.ContactId, Ct);
        host.ReferenceState = state;

        host.Clock.Advance(WhatsAppTypingIndicator.RenewAfter);
        await host.Typing.RenewalAsync(host.Work.RequestId);

        Assert.Single(host.TypingClient.Shown);
    }

    [Fact]
    public async Task A_rejected_indicator_is_logged_without_the_wamid_and_does_not_hold_the_answer_back()
    {
        await using var host = new WhatsAppAssistantInboundFixture { TypingMessageId = WaMessageId };
        host.TypingClient.Result = new(false, 131009);

        await host.Processor.RunContactAsync(host.ContactId, Ct);
        host.Clock.Advance(WhatsAppTypingIndicator.RenewAfter);
        await host.Typing.RenewalAsync(host.Work.RequestId);

        Assert.Equal(["access", "prepare", "get", "submit", "get", "complete"], host.Events);
        Assert.Single(host.TypingClient.Shown);
        var record = Assert.Single(host.TypingLogs.Collector.GetSnapshot());
        Assert.Equal(LogLevel.Warning, record.Level);
        Assert.Contains("131009", record.Message, StringComparison.Ordinal);
        Assert.Contains(host.ContactId.ToString(), record.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("wamid", record.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("0123456789", record.Message, StringComparison.Ordinal);
    }
}
