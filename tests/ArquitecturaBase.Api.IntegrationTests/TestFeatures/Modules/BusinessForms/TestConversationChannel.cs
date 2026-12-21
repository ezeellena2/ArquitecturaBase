using ArquitecturaBase.Application.Interfaces.Channels;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;

/// <summary>A channel that loads forms by chatting (AB-338), so the forms tests do not depend on the WhatsApp module that registers the real one.</summary>
internal sealed class TestConversationChannel : IStructuredConversationChannel
{
    public string ChannelId => "conversation-test";
}
