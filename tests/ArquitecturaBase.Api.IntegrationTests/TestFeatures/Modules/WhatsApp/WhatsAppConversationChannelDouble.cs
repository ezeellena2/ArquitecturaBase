using ArquitecturaBase.Application.Interfaces.Channels;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;

/// <summary>
/// AB-338, E6: the channel that loads forms by chatting, as WhatsApp will register it. Until then only the composition tests register
/// it, so a form can be published only conversing; it is neutral and is removed with the module.
/// </summary>
internal sealed class WhatsAppConversationChannelDouble : IStructuredConversationChannel
{
    public string ChannelId => "phone";
}
