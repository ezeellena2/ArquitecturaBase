using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;

/// <summary>
/// AB-338, E5: a visible question of files of a load's version, as its turn reads it: its type (photo or document, as the capture
/// compares it), its name, and how many files it takes.
/// </summary>
public sealed record WhatsAppConversationalLoadFileQuestion(Guid FieldId, string Type, string Label, int MinFiles, int MaxFiles)
{
    public override string ToString() => "WhatsAppConversationalLoadFileQuestion { Label = [REDACTED] }";
}

/// <summary>
/// Where a file of the chat goes in a load: attached to its one question, a question to ask which (the questions, in the order of the
/// version), the file of a full question that takes one to ask to replace, a full question that takes more to ask which to take out, no
/// question that takes it, a load that already holds its ten files, or a file already in it.
/// </summary>
public enum WhatsAppConversationalLoadPlacementKind { Attach, Ask, Replace, Room, NoQuestion, LoadFull, Already }

public sealed record WhatsAppConversationalLoadPlacement(WhatsAppConversationalLoadPlacementKind Kind, IReadOnlyList<Guid> FieldIds,
    Guid? Replaced = null);

/// <summary>
/// What a file does to a load in a turn: its files after it, what the new revision asks about a file (with the messages that ask it, in
/// place of what is missing or the summary), and what is said before the rest of the answer. <see cref="Use"/> are the values of a file
/// the person said yes to, for the owner to take.
/// </summary>
public sealed record WhatsAppConversationalLoadFileStep(IReadOnlyList<WhatsAppConversationalLoadFile> Files, WhatsAppConversationalLoadPending? Pending,
    string? Lead, IReadOnlyList<WhatsAppConversationalLoadMessage>? Question)
{
    public IReadOnlyDictionary<Guid, string>? Use { get; init; }

    public override string ToString() => "WhatsAppConversationalLoadFileStep { Content = [REDACTED] }";
}
