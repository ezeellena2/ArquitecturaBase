namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>
/// A channel that completes structured forms by conversing (AB-338). While none is registered, the modes of a form cannot include the
/// conversation and the front does not offer it (CC1-A); WhatsApp registers one once the conversation is calibrated.
/// </summary>
public interface IStructuredConversationChannel
{
    string ChannelId { get; }
}
