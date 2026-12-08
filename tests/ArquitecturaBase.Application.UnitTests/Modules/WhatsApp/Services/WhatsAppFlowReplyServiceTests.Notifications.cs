using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>
/// ADR 0039: a completed capture wakes the inbound round of its chat, which evaluates what to suggest next, with a notice saved in the
/// unit of work of the capture (a failed commit takes it back with the capture).
/// </summary>
public sealed partial class WhatsAppFlowReplyServiceTests
{
    [Fact]
    public async Task Completed_capture_publishes_the_notice_of_its_chat_with_the_capture()
    {
        var fixture = new Fixture();
        var message = fixture.AddReply("wamid.capture-notice", fixture.ValidAnswers("captured"));

        await fixture.Service.ProcessPendingAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WhatsAppFlowCaptureState.Completed, message.FlowCaptureState);
        Assert.True(fixture.UnitOfWork.Commits > 0);
        Assert.Equal(new WhatsAppInboundPending(message.ContactId!.Value), Assert.Single(fixture.Outbox.Published.OfType<WhatsAppInboundPending>()));
        Assert.Equal(new WhatsAppFlowDeprecationsPending(), Assert.Single(fixture.Outbox.Published.OfType<WhatsAppFlowDeprecationsPending>()));
    }

    [Fact]
    public async Task Rejected_capture_does_not_offer_a_follow_up_to_inbound()
    {
        var fixture = new Fixture();
        var answers = fixture.ValidAnswers("invalid");
        answers[fixture.Mapping[2].Key] = "not-a-number";
        var message = fixture.AddReply("wamid.rejected-notice", answers);

        await fixture.Service.ProcessPendingAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WhatsAppFlowCaptureState.Rejected, message.FlowCaptureState);
        Assert.Empty(fixture.Outbox.Published.OfType<WhatsAppInboundPending>());
        Assert.Equal(new WhatsAppFlowDeprecationsPending(), Assert.Single(fixture.Outbox.Published.OfType<WhatsAppFlowDeprecationsPending>()));
    }
}
