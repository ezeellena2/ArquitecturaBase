using ArquitecturaBase.Application.Channels;
using ArquitecturaBase.Application.Interfaces.Channels;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Application.UnitTests.Channels;

public sealed class AssistantOperationCompletionSignalTests
{
    [Theory]
    [InlineData("home")]
    [InlineData("fixture-channel")]
    [InlineData("")]
    public async Task Core_without_an_optional_channel_keeps_completion_notifications_inert(string channelId)
    {
        await using var provider = new ServiceCollection().AddApplication().BuildServiceProvider();
        var signal = provider.GetRequiredService<IAssistantOperationCompletionSignal>();
        Assert.IsType<DisabledAssistantOperationCompletionSignal>(signal);
        Assert.True(signal.NotifyAsync(channelId, Guid.NewGuid(), null, TestContext.Current.CancellationToken).IsCompletedSuccessfully);
    }
}
