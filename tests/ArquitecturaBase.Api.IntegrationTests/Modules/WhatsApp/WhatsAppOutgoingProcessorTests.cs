using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

// ADR 0039 (MW2d): the processor sends the next send of a contact when its notice arrives; when the contact comes back is the round's
// (WhatsAppOutgoingRoundServiceTests) and the notices', with the queue on (WhatsAppOutgoingPendingTests).
public sealed class WhatsAppOutgoingProcessorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_confirmed_reservation_is_progress_even_when_a_later_guard_prevents_the_post()
    {
        await using var host = new WhatsAppAssistantWorkerFixture { AllowPost = false };

        Assert.True(await host.Worker.RunContactAsync(host.Operation.ContactId, Ct));
        Assert.DoesNotContain("post", host.Events);
        Assert.DoesNotContain("complete", host.Events);
    }
}
