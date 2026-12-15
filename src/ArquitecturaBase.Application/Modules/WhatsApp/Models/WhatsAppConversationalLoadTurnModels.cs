using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;

/// <summary>
/// AB-338, E4: the active load of a conversation as its turn reads it, outside any unit of work: its form and version, the person and
/// language it started with, its revision and receipt state, and its values and files.
/// </summary>
public sealed record WhatsAppConversationalLoadRow(Guid LoadId, Guid ContactId, Guid DefinitionId, Guid VersionId, Guid ActorUserId,
    long LinkRevision, string Culture, WhatsAppConversationalLoadState State, long Revision, bool ReceiptSpent, bool ReceiptUncertain,
    IReadOnlyDictionary<string, string> Values, IReadOnlyList<WhatsAppConversationalLoadFile> Files)
{
    public static WhatsAppConversationalLoadRow From(WhatsAppConversationalLoad load) =>
        new(load.Id, load.ContactId, load.DefinitionId, load.VersionId, load.ActorUserId, load.LinkRevision, load.Culture, load.State,
            load.Revision, load.ReceiptSpent, load.ReceiptUncertain, load.Values, load.Files)
        {
            Pending = load.Pending,
            ReviewFieldIds = load.ReviewFieldIds,
            DefaultFieldIds = load.DefaultFieldIds,
        };

    /// <summary>E5: what the revision asked about a file, which a tap on its options answers.</summary>
    public WhatsAppConversationalLoadPending? Pending { get; init; }

    public IReadOnlyCollection<Guid> ReviewFieldIds { get; init; } = [];

    public IReadOnlyCollection<Guid>? DefaultFieldIds { get; init; }

    public IReadOnlyCollection<Guid>? FillDefaultFieldIds { get; init; }

    public override string ToString() => "WhatsAppConversationalLoadRow { Values = [REDACTED] }";
}

/// <summary>
/// AB-338, rule 7: what <c>whatsapp.form-load@1</c> answers: the reading of E3, as the one builder of Formularios makes it, so the
/// worst case measured when publishing is what the engine gets.
/// </summary>
public sealed record WhatsAppConversationalLoadReadingPayload(string Form, IReadOnlyList<StructuredConversationQuestion> Questions)
    : AssistantCapabilityPayload;

/// <summary>
/// AB-338, rule 7: what <c>whatsapp.form-load.propose@1</c> proposes for the load and revision the turn read: what the message does to it
/// (<see cref="WhatsAppConversationalLoadIntents"/>) and, for a change, each value by the question's id with the words it came from.
/// It never confirms: «Confirmar» of the latest summary is the only thing that saves.
/// </summary>
public sealed record WhatsAppConversationalLoadProposalPayload(Guid LoadId, long Revision, string Intent,
    IReadOnlyList<WhatsAppConversationalLoadProposedChange> Changes) : AssistantCapabilityPayload
{
    /// <summary>E5: the file to take out, as the person named it (its time or its name), or null.</summary>
    public string? File { get; init; }
}

/// <summary>One value the assistant proposes for a question (null empties it) and the person's words it took it from, if any.</summary>
public sealed record WhatsAppConversationalLoadProposedChange(Guid FieldId, string? Value, string? Heard)
{
    public override string ToString() => "WhatsAppConversationalLoadProposedChange { Content = [REDACTED] }";
}

/// <summary>
/// What a message does to a load: changes values; asks to save it («sí, guardalo», answered with the summary and its buttons); cancels it;
/// cancels it and asks for something else (the rest is attended by the general turn, CC-D6); may want to cancel it (asked, never
/// cancelled); asks for another form (it asks to cancel this one first); needs a person; or takes a file out (E5).
/// </summary>
public static class WhatsAppConversationalLoadIntents
{
    public const string Change = "change";
    public const string Confirm = "confirm";
    public const string Cancel = "cancel";
    public const string CancelAndAsk = "cancelAndAsk";
    public const string Unsure = "unsure";
    public const string OtherForm = "otherForm";
    public const string HandOff = "handOff";
    public const string RemoveFile = "removeFile";

    public static readonly IReadOnlyList<string> All = [Change, Confirm, Cancel, CancelAndAsk, Unsure, OtherForm, HandOff, RemoveFile];
}

/// <summary>
/// AB-338: a proposal checked by the owner outside the unit of work, for the load and revision it was made on. <see cref="Proposal"/> is
/// null when the intent does not read the form (cancelling). <see cref="Heard"/> keeps the words each value came from,
/// <see cref="Said"/> the questions whose words are, as written, in the person's message, and <see cref="Written"/> what the person
/// wrote in the messages of the turn, against which every value taken is checked (CC-D4).
/// </summary>
public sealed record WhatsAppConversationalLoadTurnPlan(Guid ProposalId, WhatsAppConversationalLoadProposalPayload Payload,
    StructuredConversationProposal? Proposal, IReadOnlyDictionary<Guid, string> Heard, IReadOnlySet<Guid> Said, string? Written = null)
{
    /// <summary>B3: the name of the form, which cancelling and expiring say; null when its owner did not give it.</summary>
    public string? Form { get; init; }

    /// <summary>E5: what a file of the chat, or a tap on what the revision asked about one, does to the load's files.</summary>
    public WhatsAppConversationalLoadFileStep? FileStep { get; init; }

    /// <summary>E5: how the load's files are named (and the one that came), by message, in the business's zone.</summary>
    public IReadOnlyDictionary<Guid, WhatsAppConversationalLoadGoneFile> Described { get; init; } =
        new Dictionary<Guid, WhatsAppConversationalLoadGoneFile>();

    /// <summary>E5 (rule 2): the files whose copy is no longer kept, noticed before building the answer.</summary>
    public IReadOnlyList<WhatsAppConversationalLoadGoneFile> Gone { get; init; } = [];

    public string TimeZoneId { get; init; } = "UTC";

    public override string ToString() => "WhatsAppConversationalLoadTurnPlan { Content = [REDACTED] }";
}

/// <summary>
/// B1: a load that starts from the proposal of a form conversed: the form and version, the conversation's language, the form's proposal
/// (it names the offer of the day), what Formularios made of its values, and what the person wrote, against which they are checked (CC-D4).
/// </summary>
public sealed record WhatsAppConversationalLoadStart(Guid DefinitionId, Guid VersionId, string Culture, Guid ProposalId,
    StructuredConversationProposal Made, string? Said)
{
    /// <summary>When another load is already active in the conversation, its current state so StartAsync asks to cancel it first.</summary>
    public WhatsAppConversationalLoadTurnPlan? ExistingActive { get; init; }

    public override string ToString() => "WhatsAppConversationalLoadStart { Content = [REDACTED] }";
}

/// <summary>Context read outside the unit of work when a <c>FORM_LOAD_ANSWER:</c> tap no longer matches the active option as sent.</summary>
public sealed record WhatsAppConversationalLoadReplacedAnswer(Guid? TappedLoadId, long TappedRevision, string FieldHash,
    WhatsAppConversationalLoadTurnPlan? Plan)
{
    public override string ToString() => "WhatsAppConversationalLoadReplacedAnswer { Content = [REDACTED] }";
}
