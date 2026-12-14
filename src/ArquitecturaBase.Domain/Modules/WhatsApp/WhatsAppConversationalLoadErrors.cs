using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.WhatsApp;

/// <summary>AB-338: what stops the load in course of a conversation, and the reasons it keeps when it goes back in course or ends.</summary>
public static class WhatsAppConversationalLoadErrors
{
    public static readonly Error StaleSummary = Error.Conflict("WhatsApp.ConversationalLoad.StaleSummary", "The summary was not the latest one.");
    public static readonly Error NotInProgress = Error.Conflict("WhatsApp.ConversationalLoad.NotInProgress", "The load is not in course.");
    public static readonly Error NotPaused = Error.Conflict("WhatsApp.ConversationalLoad.NotPaused", "Only a paused load can be discarded.");
    public static readonly Error Expired = Error.Conflict("WhatsApp.ConversationalLoad.Expired", "The load expired.");
    public static readonly Error ReceiptMismatch = Error.Conflict("WhatsApp.ConversationalLoad.ReceiptMismatch", "Another revision of the load is being confirmed.");
    public static readonly Error RevisionConflict = Error.Conflict("WhatsApp.ConversationalLoad.RevisionConflict", "The load changed. Read it again.");
    public static readonly Error NotFound = Error.NotFound("WhatsApp.ConversationalLoad.NotFound", "The conversation has no load in course.");
    public static readonly Error InvalidValues = Error.Validation("WhatsApp.ConversationalLoad.InvalidValues", "The values or files of the load are not valid.");
    public static readonly Error FileUnavailable = Error.Conflict("WhatsApp.ConversationalLoad.FileUnavailable", "A file of the load is no longer kept.");
    public static readonly Error LinkChanged = Error.Conflict("WhatsApp.ConversationalLoad.LinkChanged", "The account of the conversation changed.");
    public static readonly Error ConfirmFailed = Error.Conflict("WhatsApp.ConversationalLoad.ConfirmFailed", "The confirmation kept failing and a person takes it.");
    public static readonly Error OwnerUnavailable = Error.Conflict("WhatsApp.ConversationalLoad.OwnerUnavailable", "The forms could not save the response now.");
    public static readonly Error ReceiptInUse = Error.Conflict("WhatsApp.ConversationalLoad.ReceiptInUse", "The summary is still current with its receipt.");
}
