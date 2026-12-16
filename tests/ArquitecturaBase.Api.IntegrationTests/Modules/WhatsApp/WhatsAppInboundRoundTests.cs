using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>
/// ADR 0039 (MW2b): cómo termina la vuelta de los pasos de un contacto, que la vuelta del servicio usa para decidir cuándo vuelve
/// (sus tests están en Application). Sin base ni Docker: los pasos son los dobles del fixture.
/// </summary>
public sealed class WhatsAppInboundRoundTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_that_runs_every_step_is_done()
    {
        await using var host = new WhatsAppAssistantInboundFixture { HasWork = false };

        Assert.Equal(WhatsAppInboundRoundOutcome.Done, await host.Processor.RunContactAsync(host.ContactId, Ct));
    }

    [Fact]
    public async Task A_stale_signal_for_a_missing_contact_ends_instead_of_retrying_forever()
    {
        await using var host = new WhatsAppAssistantInboundFixture { ContactTaken = true };
        Assert.Equal(WhatsAppInboundRoundOutcome.Done, await host.Processor.RunContactAsync(Guid.NewGuid(), Ct));
        Assert.Equal(["access"], host.Events);
    }

    [Fact]
    public async Task A_contact_that_another_holds_is_skipped_without_its_steps()
    {
        await using var host = new WhatsAppAssistantInboundFixture { ContactTaken = true };

        Assert.Equal(WhatsAppInboundRoundOutcome.Skipped, await host.Processor.RunContactAsync(host.ContactId, Ct));
        Assert.Equal(["access"], host.Events);
    }

    [Fact]
    public async Task A_step_that_throws_is_logged_and_the_round_says_it_failed()
    {
        await using var host = new WhatsAppAssistantInboundFixture { FailPrepare = true };

        Assert.Equal(WhatsAppInboundRoundOutcome.Failed, await host.Processor.RunContactAsync(host.ContactId, Ct));
    }
}
