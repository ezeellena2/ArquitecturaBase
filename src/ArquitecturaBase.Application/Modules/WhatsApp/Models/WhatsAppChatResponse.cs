using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;

public record WhatsAppChatResponse(
    Guid Id, string? ProfileName, string? PhoneNumber, WhatsAppConversationMode Mode, long ModeRevision,
    DateTime LastInboundAtUtc, long LastInboundSequence, int UnreadCount, string? Preview,
    WhatsAppMessagePurpose PreviewPurpose = WhatsAppMessagePurpose.Unclassified, WhatsAppAccessEventKind? PreviewAccessEventKind = null,
    // Derivar (AS4): only a conversation that needs a person carries it.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] WhatsAppNeedsPersonResponse? NeedsPerson = null);

/// <summary>
/// «Necesita una persona»: the stable code of the reason (a case, the daily limit, an owner's own reason), the reason the business
/// wrote in a case, as written, and since when.
/// </summary>
public sealed record WhatsAppNeedsPersonResponse(string ReasonCode, string? Reason, DateTime AtUtc);

/// <summary>
/// A page of the inbox and whether another one follows (A2, 2026-12-12): every operator's inbox is read again on every notice, so it
/// is read without counting every contact.
/// </summary>
public sealed record WhatsAppChatsResponse(IReadOnlyList<WhatsAppChatResponse> Items, int Page, int PageSize, bool HasNext);

public sealed record WhatsAppMessageResponse(
    Guid Id, WhatsAppMessageDirection Direction, WhatsAppMessageKind Kind, string? Body, DateTime OccurredAtUtc,
    long InboundSequence, Guid? OperatorUserId, WhatsAppMessageStatus? Status, int? ErrorCode,
    WhatsAppMessagePurpose Purpose = WhatsAppMessagePurpose.Unclassified, WhatsAppAccessEventKind? AccessEventKind = null,
    WhatsAppFormPresentationResponse? Form = null, WhatsAppFormReplyResponse? FormReply = null,
    WhatsAppMessageOrigin Origin = WhatsAppMessageOrigin.Conversation,
    WhatsAppAssistantExplanationResponse? Assistant = null, IReadOnlyList<string>? QuickReplies = null, WhatsAppAudioResponse? Audio = null,
    // Only a received spreadsheet carries its normalized name; the other messages keep their shape.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SpreadsheetName = null,
    // W1-A: only a received location carries its point.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] WhatsAppLocationPointResponse? Location = null,
    // Casos del asistente: only a reply of the agent carries «Por qué respondió esto».
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] WhatsAppAssistantReplyResponse? AssistantReply = null,
    // Task 8 of the documents: only a received document carries its name, kind and pages while its descriptor lives.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] WhatsAppReceivedDocumentResponse? Document = null,
    // W3: only a shared contact carries its first card, while its content lives.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] WhatsAppSharedContactResponse? Contact = null,
    // Review of task 9 of the documents: only a question that went as a list carries the label of its button, and only what the assistant
    // sent for a file the person sent says so (its body, which may carry what was read, needs formrecords.read).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ListButton = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool LoadsFile = false,
    // W3 (task 24): only a resend of the form carries «Prellenado con», with the privacy of «Por qué lo mandó».
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<WhatsAppSharedPrefillResponse>? Prefill = null,
    // VC1-A (task 29): only the notice of the loads of a spreadsheet carries «Por qué lo propuso», seen with whatsapp.read.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] WhatsAppSpreadsheetRowsResponse? SpreadsheetRows = null,
    // H9: a message that went out and Meta later reported as failed says why, by the stable code of its error code.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? FailureCode = null)
{
    /// <summary>AB-338: a text of a load that says values of the form; its body needs formrecords.read.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool LoadValues { get; init; }
    /// <summary>CC-D9 (AB-338): a tap on a load's summary while a person had the conversation, only marked; absent otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WhatsAppLoadTapResponse? LoadTap { get; init; }
}
public sealed record WhatsAppLocationPointResponse(decimal Latitude, decimal Longitude)
{
    public override string ToString() => "WhatsAppLocationPointResponse { Content = [REDACTED] }";
}

/// <summary>
/// W3: the first card of a shared contact, as it came: its formatted name (null when it has none, never empty) and up to ten phones, each
/// one a line in the chat.
/// </summary>
public sealed record WhatsAppSharedContactResponse(string? Name, IReadOnlyList<string> Phones)
{
    public override string ToString() => "WhatsAppSharedContactResponse { Content = [REDACTED] }";
}
/// <summary>
/// W3 (task 24): «Prellenado con» of a resend: what went into a question from what the person shared, with its label in the language of
/// the send.
/// </summary>
public sealed record WhatsAppSharedPrefillResponse(string Label, string Value)
{
    public override string ToString() => "WhatsAppSharedPrefillResponse { Content = [REDACTED] }";
}
public sealed record WhatsAppFormReplyResponse(string State, Guid? DefinitionId, Guid? VersionId, long? VersionNumber,
    string? Name, Guid? RecordId, string? Number, IReadOnlyList<WhatsAppFormReplyValueResponse>? Values, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? RejectionCode = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? RejectedQuestion = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? FileCount = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] DateTime? ReceivedAtUtc = null)
{
    /// <summary>The mark the chat shows when the response was later corrected («Replaced») or voided («Voided»).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Amendment { get; init; }
    /// <summary>W3 (task 24): a reply the send did not keep because it already had its response, with the number of the one it kept.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SavedNumber { get; init; }
    /// <summary>CC8-A (AB-338): the response of a load conversed with the assistant, on the tap that confirmed it.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Conversational { get; init; }
    /// <summary>Its approval, when it has one: «PendingApproval», «Approved» or «Rejected»; only a conversational one says it.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Approval { get; init; }
}
public sealed record WhatsAppFormReplyValueResponse(Guid FieldId, string Key, string Type, string Label, object? Value);

public sealed record WhatsAppOutgoingMessageResponse(
    Guid Id, Guid RequestId, Guid? OperatorUserId, string? Body, DateTime RequestedAtUtc,
    WhatsAppOutgoingMessageState State, string? WaMessageId, WhatsAppFormPresentationResponse? Form = null,
    string? RecoveryPath = null, WhatsAppOutgoingMessageKind Kind = WhatsAppOutgoingMessageKind.Text,
    WhatsAppMessageOrigin Origin = WhatsAppMessageOrigin.Conversation,
    WhatsAppAssistantExplanationResponse? Assistant = null, IReadOnlyList<string>? QuickReplies = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] WhatsAppAssistantReplyResponse? AssistantReply = null,
    // Review of task 9 of the documents: as in the messages, the button of a list and the mark of a send for a file.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ListButton = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool LoadsFile = false,
    // W3 (task 24): as in the messages, «Prellenado con» of a queued resend.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<WhatsAppSharedPrefillResponse>? Prefill = null,
    // VC1-A (task 29): as in the messages, «Por qué lo propuso» of a queued notice of the loads.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] WhatsAppSpreadsheetRowsResponse? SpreadsheetRows = null,
    // H2: who marked an uncertain send as reviewed, and when; only a reviewed one has it.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Guid? ReviewedByUserId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] DateTime? ReviewedAtUtc = null,
    // H9: why a failed send did not go out, one stable code per kind of refusal; only a failed one that says has it.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? FailureCode = null)
{
    /// <summary>AB-338: as in the messages, a queued text of a load that says values of the form.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool LoadValues { get; init; }
}

/// <summary>A line of the chat for what the assistant decided without a message, with its why.</summary>
public sealed record WhatsAppAssistantEventResponse(Guid Id, DateTime AtUtc, WhatsAppAssistantReplyResponse Reply);

public sealed record WhatsAppThreadResponse(
    WhatsAppThreadContactResponse Contact, IReadOnlyList<WhatsAppMessageResponse> Messages,
    IReadOnlyList<WhatsAppOutgoingMessageResponse> Outgoing, DateTime? BeforeAtUtc, Guid? BeforeId,
    bool CanReadFormRecords = false)
{
    public required AssistantAvailabilityResponse AssistantAvailability { get; init; }
    public WhatsAppAssistantSuggestionPointerResponse? AssistantSuggestion { get; init; }
    /// <summary>
    /// Casos del asistente: «Sin respuesta del asistente» and handoffs that sent nothing, in the page's span, oldest first; absent
    /// when there is none.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<WhatsAppAssistantEventResponse>? AssistantEvents { get; init; }
    /// <summary>CC8-A (AB-338): the load in course of the conversation, for the strip above the thread; absent when there is none.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WhatsAppChatLoadResponse? Load { get; init; }
}

public sealed record ListWhatsAppMessagesRequest(Guid ContactId, DateTime? BeforeAtUtc = null, Guid? BeforeId = null, int Limit = 50);
public sealed record SendWhatsAppTextRequest(Guid ContactId, Guid RequestId, string? Body);
public sealed record ChangeWhatsAppModeRequest(Guid ContactId, WhatsAppConversationMode Mode, long ExpectedRevision);
public sealed record MarkWhatsAppChatReadRequest(Guid ContactId, long ThroughSequence);
