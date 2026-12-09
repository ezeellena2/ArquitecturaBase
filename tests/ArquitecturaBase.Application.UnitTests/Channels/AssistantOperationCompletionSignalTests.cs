using ArquitecturaBase.Application.Interfaces.Channels;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Application.UnitTests.Channels;

public sealed class AssistantOperationCompletionSignalTests
{
    [Fact]
    public async Task Core_without_optional_channels_registers_no_fallback_completion_signal()
    {
        await using var provider = new ServiceCollection().AddApplication().BuildServiceProvider();
        Assert.Empty(provider.GetServices<IAssistantOperationCompletionSignal>());
    }
}
