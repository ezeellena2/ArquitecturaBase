using ArquitecturaBase.Application.Interfaces.Channels;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Channels;

// AB-338, E6: WhatsApp carries the conversation of forms (regla 8). The load itself is WhatsAppConversationalLoadService; this
// channel only tells Formularios that the mode can be published and offered.
internal sealed class WhatsAppConversationChannel : IStructuredConversationChannel
{
    public string ChannelId => "phone";
}
