using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Channels;

// AB-338, E6: with the live qualification in green, WhatsApp carries the conversation of forms (regla 8), so the server
// declares `form-conversation` wherever the module is installed.
public sealed class WhatsAppConversationChannelTests
{
    [Fact]
    public void The_whatsapp_module_registers_one_phone_channel_that_carries_the_conversation()
    {
        var services = new ServiceCollection().AddWhatsAppApplication().AddWhatsAppApplication();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var channel = Assert.Single(scope.ServiceProvider.GetServices<IStructuredConversationChannel>());

        Assert.Equal("phone", channel.ChannelId);
    }
}
