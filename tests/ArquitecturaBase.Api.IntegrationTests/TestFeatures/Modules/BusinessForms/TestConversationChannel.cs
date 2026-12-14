using ArquitecturaBase.Application.Interfaces.Channels;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;

/// <summary>A channel that loads forms by chatting: until WhatsApp registers one, only the tests have it (AB-338).</summary>
internal sealed class TestConversationChannel : IStructuredConversationChannel
{
    public string ChannelId => "conversation-test";
}
