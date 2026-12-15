using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;

/// <summary>
/// AB-338, rule 4: what step 2 of confirming a load sends with its receipt, the same on every retry, so the owner's capture answers the
/// same: the files as they were sealed with the receipt.
/// </summary>
public sealed record WhatsAppConversationalLoadCaptureRow(Guid LoadId, Guid ContactId, Guid ReceiptId, Guid DefinitionId, Guid VersionId,
    Guid ActorUserId, string Culture, DateTime SubmittedAtUtc, IReadOnlyDictionary<string, string> Values,
    IReadOnlyList<WhatsAppConversationalLoadSealedFile> Files)
{
    public static WhatsAppConversationalLoadCaptureRow From(WhatsAppConversationalLoad load) =>
        new(load.Id, load.ContactId, load.ReceiptId, load.DefinitionId, load.VersionId, load.ActorUserId, load.Culture,
            load.ReceiptIssuedAtUtc, load.Values, load.ConfirmingFiles);

    public override string ToString() => "WhatsAppConversationalLoadCaptureRow { Values = [REDACTED] }";
}

/// <summary>
/// AB-338, rule 4: what step 2 brought back for step 3: the owner's answer and, when it said the version is no longer conversed, the
/// version it is conversed in now (CC-D10), or none.
/// </summary>
public sealed record WhatsAppConversationalLoadOutcome(Guid LoadId, Guid ReceiptId, StructuredRecordCaptureResponse Capture,
    StructuredConversationVersionMove? Move)
{
    /// <summary>CC-D10: what Formularios makes of the load in the version it moves to; null when it could not say.</summary>
    public StructuredConversationProposal? Moved { get; init; }

    /// <summary>CC-D10 and E5: how the files that follow in the moved version are named, read outside the unit of work.</summary>
    public IReadOnlyDictionary<Guid, WhatsAppConversationalLoadGoneFile>? Described { get; init; }

    public override string ToString() => "WhatsAppConversationalLoadOutcome { Content = [REDACTED] }";
}

/// <summary>
/// What step 1 did with a tap: answered it (it is marked); took the receipt of its revision («confirmando», marked when the owner
/// answers); or left it for the round that is confirming the load, without answering or marking it.
/// </summary>
public enum WhatsAppConversationalLoadTapResponse { Answered, Confirming, InFlight }

/// <summary>Rule 2: a file of the load whose copy is no longer kept, and how its notice names it: a photo by when it arrived, a document by its name.</summary>
public sealed record WhatsAppConversationalLoadGoneFile(Guid MessageId, bool IsPhoto, string Name, DateTime ReceivedAtUtc)
{
    public override string ToString() => "WhatsAppConversationalLoadGoneFile { Name = [REDACTED] }";
}

/// <summary>CC-D9: an operator discards the load paused by Atención manual, with the revision they saw (409 when it changed).</summary>
public sealed record DiscardWhatsAppConversationalLoadRequest(Guid ContactId, Guid LoadId, long ExpectedRevision);
