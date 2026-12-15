namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;

/// <summary>
/// AB-338, E4 (rule 3): one visible question of a load's summary as the person reads it: its value as the server shows it, or none
/// («—»), the section it opens or follows, and its marks: the option it starts with, what changed and what the assistant deduced from
/// what the person said (CC-D4), with the words heard when the server found them in the message. A question of files (E5) says how many
/// it holds, which the summary counts apart from the answers.
/// </summary>
public sealed record WhatsAppConversationalLoadLine(string Label, string? Display, string? Section = null, bool IsDefault = false,
    bool Changed = false, bool Review = false, string? Heard = null, int? Files = null)
{
    public override string ToString() => "WhatsAppConversationalLoadLine { Content = [REDACTED] }";
}

/// <summary>How a missing question is asked: by text, with yes or no, with its options (buttons, a list or words, by how many) or as files.</summary>
public enum WhatsAppConversationalLoadAskKind { Text, YesNo, Options, File }

/// <summary>The one question a load asks next, with the titles of its options when it has them, or the files it needs at least.</summary>
public sealed record WhatsAppConversationalLoadAsk(string Label, WhatsAppConversationalLoadAskKind Kind, IReadOnlyList<string>? Options = null,
    int MinFiles = 0)
{
    public override string ToString() => "WhatsAppConversationalLoadAsk { Content = [REDACTED] }";
}

/// <summary>
/// One message of a load: a text, a text with up to three buttons, or a text with a list of up to ten rows and the button that opens
/// it. The caller gives each button and row its id, in order.
/// </summary>
public sealed record WhatsAppConversationalLoadMessage(string Body, IReadOnlyList<string>? Buttons = null, IReadOnlyList<string>? Rows = null,
    string? ListButton = null)
{
    public override string ToString() => "WhatsAppConversationalLoadMessage { Content = [REDACTED] }";
}
