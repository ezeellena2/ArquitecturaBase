namespace ArquitecturaBase.Domain.Modules.BusinessForms;

/// <summary>How a channel completes a published version (CC-D1, AB-338): the channel's form, conversing with the assistant, or both.</summary>
[Flags]
public enum FormChannelModes
{
    /// <summary>No channel completes it: it is loaded only in the app (SA1-A).</summary>
    None = 0,
    ChannelForm = 1,
    Conversation = 2,
}
