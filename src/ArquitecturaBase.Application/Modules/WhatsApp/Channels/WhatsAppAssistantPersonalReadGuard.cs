using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Channels;

internal sealed class WhatsAppAssistantPersonalReadGuard(IWhatsAppAssistantAgentRepository agents) : IAssistantPersonalReadGuard
{
    // The engine prepares the offer and handles the provider response in separate scopes. Read the saved action directly each time.
    public async Task<bool> AllowsAsync(AssistantChannelContext context, CancellationToken ct) =>
        context.ChannelId != "whatsapp-assistant"
        || WhatsAppAssistantCapabilityPolicy.AllowsPersonalRead((await agents.GetMainAsync(ct))?.Limits);
}
