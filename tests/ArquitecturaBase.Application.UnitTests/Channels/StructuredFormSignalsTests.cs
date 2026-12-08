using ArquitecturaBase.Application.Channels;
using ArquitecturaBase.Application.Interfaces.Channels;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Application.UnitTests.Channels;

public sealed class StructuredFormSignalsTests
{
    [Fact]
    public async Task Core_without_optional_modules_keeps_publication_signal_inert_and_retirement_participants_empty()
    {
        await using var provider = new ServiceCollection().AddApplication().BuildServiceProvider();

        var publication = provider.GetRequiredService<IStructuredFormPublicationSignal>();
        Assert.IsType<DisabledStructuredFormPublicationSignal>(publication);
        publication.NotifyUpdated(Guid.NewGuid());

        Assert.Empty(provider.GetServices<IStructuredFormRetirementSignal>());
    }
}
