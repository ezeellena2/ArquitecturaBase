using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

// CC1-A: the channel modes of a draft in the contract («channelForm», «conversation») and in the model. The channel form alone is
// null in both, so what existed keeps its bytes.
public static class FormChannelModePolicy
{
    public const string ChannelForm = "channelForm", Conversation = "conversation";

    public static bool Valid(IReadOnlyList<string> modes) => modes.Count > 0 && modes.All(mode => mode is ChannelForm or Conversation)
        && modes.Distinct(StringComparer.Ordinal).Count() == modes.Count;

    public static FormChannelModes? Parse(IReadOnlyList<string>? modes) => modes is null ? null
        : modes.Aggregate(FormChannelModes.None, (all, mode) => all | (mode == Conversation ? FormChannelModes.Conversation : FormChannelModes.ChannelForm));

    public static IReadOnlyList<string>? Contract(FormChannelModes? modes) => modes is null or FormChannelModes.ChannelForm or FormChannelModes.None ? null
        : modes.Value.HasFlag(FormChannelModes.ChannelForm) ? [ChannelForm, Conversation] : [Conversation];

    public static bool Converses(IReadOnlyList<string>? modes) => modes?.Contains(Conversation, StringComparer.Ordinal) == true;

    // What a draft asks a channel to do: nothing only in the app; without modes, the channel form.
    public static FormChannelModes Requested(bool appOnly, IReadOnlyList<string>? modes) =>
        appOnly ? FormChannelModes.None : Parse(modes) ?? FormChannelModes.ChannelForm;
}
