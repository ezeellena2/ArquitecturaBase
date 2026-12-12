using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Domain.ValueObjects;
namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;
public sealed record WhatsAppFormPreparationResponse
{
    public WhatsAppFormPreparationResponse(string culture, string recipientContextRevision, StructuredFormPreparationResponse preparation)
    {
        Culture = culture;
        RecipientContextRevision = recipientContextRevision;
        Preparation = new(preparation.Catalogs.Select(offer =>
            new WhatsAppFormCatalogSummary(offer.FieldId, offer.Label, offer.Options.Count)).ToArray(), preparation.Issues);
    }

    public string Culture { get; }
    public string RecipientContextRevision { get; }
    public WhatsAppFormPreparationSummary Preparation { get; }
}
public sealed record WhatsAppFormCatalogSummary(Guid FieldId, string Label, int Count);
public sealed record WhatsAppFormPreparationSummary(IReadOnlyList<WhatsAppFormCatalogSummary> Catalogs,
    IReadOnlyList<StructuredFormPreparationIssue> Issues)
{
    public bool CanSend => Issues.Count == 0;
}
public sealed record SendWhatsAppFormRequest(Guid ContactId, Guid RequestId, Guid DefinitionId, Guid VersionId,
    long ExpectedModeRevision, string? ExpectedRecipientContextRevision, string? Message,
    bool TemplateConsent = false, string? ExpectedTemplateRevision = null)
{
    public override string ToString() => "SendWhatsAppFormRequest { Content and Context = [REDACTED] }";
}
public sealed record WhatsAppFormPresentationRow(Guid DefinitionId, Guid VersionId, int VersionNumber, string NameJson, string Culture)
{
    /// <summary>W1-A: only a location request carries how its send stands.</summary>
    public WhatsAppFlowLocationRow? Location { get; init; }
    public override string ToString() => "WhatsAppFormPresentationRow { Name = [REDACTED] }";
}
public sealed record WhatsAppFlowLocationRow(WhatsAppFlowLocationState State, DateTime ExpiresAtUtc);
public sealed record WhatsAppFormPresentationResponse(Guid DefinitionId, Guid VersionId, int VersionNumber, IReadOnlyDictionary<string, string> Name, string Culture)
{
    /// <summary>
    /// W1-A: on a location request, how its send stands: «Requested», «Received» or «Skipped», and until when it waits. The other
    /// messages keep their shape.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WhatsAppFlowLocationResponse? Location { get; init; }
    public override string ToString() => "WhatsAppFormPresentationResponse { Name = [REDACTED] }";
}
public sealed record WhatsAppFlowLocationResponse(string State, DateTime ExpiresAtUtc);
public sealed record WhatsAppFlowSessionPayload(int Format, Guid ContactId, Guid UserId, Guid? OperatorUserId,
    Guid DefinitionId, Guid VersionId, Guid BindingId, string Culture, string RecipientRevision, long ModeRevision,
    string MetaFlowId, string TechnicalName, string ExpectedHash, string Token, string ButtonText, string StartScreen,
    WhatsAppFlowAccountContext Account, IReadOnlyList<StructuredFormCatalogOffer>? Catalogs = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] WhatsAppMessageOrigin Origin = WhatsAppMessageOrigin.Conversation)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WhatsAppApprovedChatTemplate? Template { get; init; }

    public override string ToString() => "WhatsAppFlowSessionPayload { Content = [REDACTED] }";
}
public sealed record WhatsAppFormBindingRow(Guid BindingId, Guid OperationId, Guid NeutralOperationId, Guid DefinitionId,
    Guid VersionId, string Culture, string TechnicalName, string MetaFlowId, byte[] ProtectedProjection, byte[] ProtectedManifest)
{
    public override string ToString() => "WhatsAppFormBindingRow { Content = [REDACTED] }";
}
public sealed record WhatsAppFormDispatchRow(Guid OutgoingId, Guid SessionId, string TokenHash, Guid ContactId, string? WaId, Guid UserId, Guid? OperatorUserId,
    Guid DefinitionId, Guid VersionId, Guid BindingId, string Culture, byte[] ProtectedPayload, DateTime ExpiresAtUtc,
    WhatsAppOutgoingMessageState State, string? Body, WhatsAppConversationMode Mode, long ModeRevision, DateTime LastInboundAtUtc)
{
    public WhatsAppMessageOrigin Origin { get; init; }
    public byte[]? ProtectedAssistantContent { get; init; }
    public DateTime? AssistantContentExpiresAtUtc { get; init; }
    public Guid BindingOperationId { get; init; }
    public byte[]? ProtectedProjection { get; init; }
    /// <summary>
    /// W3: a resend of the send, which goes out with what was shared over its prefill, and only while the send has no reply. O49: also the
    /// form again after a reply Meta could not deliver, which carries what the send took, if anything.
    /// </summary>
    public bool IsResend { get; init; }
    public bool IsTemplate { get; init; }
    /// <summary>W3: the send took something shared (<c>SharedContentJson</c>), so its resend goes out only with what was written.</summary>
    public bool TookShared { get; init; }
    /// <summary>VC1-A (task 29): the footer of the Flow of a load, only for Meta.</summary>
    public string? Footer { get; init; }
    public byte[]? ProtectedSharedValues { get; init; }
    public WhatsAppFlowCaptureState CaptureState { get; init; }
    /// <summary>W3: an inbound reply is attached to the send, captured or not yet (its files may be downloading).</summary>
    public bool HasReply { get; init; }
    public override string ToString() => "WhatsAppFormDispatchRow { Content = [REDACTED] }";
}

/// <summary>W1-A: a send that waits for its location and the request that opened it, whose sender its Flow continues.</summary>
public sealed record WhatsAppFlowLocationWait(WhatsAppFlowSession Session, WhatsAppOutgoingMessage Request)
{
    /// <summary>VC1-A: the request is a load of a spreadsheet (a reference of its loads, ordinal from 1, that carries it): its Flow has a footer.</summary>
    public bool Load { get; init; }
}

public sealed record WhatsAppFlowReplySessionRow(Guid SessionId, Guid ContactId, Guid UserId, Guid DefinitionId,
    Guid VersionId, Guid BindingId, Guid OperationId, string Culture, byte[] ProtectedProjection, string Prefix,
    string TokenHash, byte[] ProtectedPayload, DateTime ExpiresAtUtc, bool IsCurrentActiveRecipient,
    WhatsAppFlowCaptureState CaptureState, string? CaptureErrorCode, Guid? OperatorUserId, string? RejectedQuestion = null)
{
    public WhatsAppMessageOrigin Origin { get; init; }
    public byte[]? ProtectedAssistantContent { get; init; }
    public DateTime? AssistantContentExpiresAtUtc { get; init; }
    /// <summary>W1-A: the location the send received before its Flow; the reply takes it as the answer of its question.</summary>
    public WhatsAppFlowLocationState LocationState { get; init; }
    public decimal? LocationLatitude { get; init; }
    public decimal? LocationLongitude { get; init; }
    public override string ToString() => "WhatsAppFlowReplySessionRow { Content = [REDACTED] }";
}

public sealed record WhatsAppPendingFlowReplyRow(string WaMessageId, Guid ContactId, DateTime OccurredAtUtc,
    byte[] ProtectedResponse);

public sealed record WhatsAppFlowMessageResponse : WhatsAppOutboundMessage
{
    public WhatsAppFlowMessageResponse(PhoneNumber to, string body, string buttonText, string flowId, string flowToken,
        string startScreen, WhatsAppFlowAccountContext account, IReadOnlyList<StructuredFormCatalogOffer>? catalogs = null,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string,string>>? initialValues = null) : base(to)
    {
        Body = WhatsAppMessageLimits.Require(body, MaxInteractiveBodyLength, nameof(body));
        if (!WhatsAppOutgoingMessage.IsVisibleBody(Body))
            throw new ArgumentException("The Flow message body must contain visible, storable text.", nameof(body));
        ButtonText = WhatsAppMessageLimits.Require(buttonText, 20, nameof(buttonText));
        if (string.IsNullOrWhiteSpace(flowId) || !flowId.All(char.IsAsciiDigit))
            throw new ArgumentException("The provider Flow id must be numeric.", nameof(flowId));
        FlowId = flowId;
        FlowToken = WhatsAppMessageLimits.Require(flowToken, 128, nameof(flowToken));
        StartScreen = WhatsAppMessageLimits.Require(startScreen, 64, nameof(startScreen));
        Account = account ?? throw new ArgumentNullException(nameof(account));
        Catalogs = catalogs ?? [];
        InitialValues = initialValues ?? new Dictionary<string,IReadOnlyDictionary<string,string>>();
    }

    public string Body { get; }
    public string ButtonText { get; }
    public string FlowId { get; }
    public string FlowToken { get; }
    public string StartScreen { get; }
    public WhatsAppFlowAccountContext Account { get; }
    public WhatsAppApprovedChatTemplate? Template { get; init; }
    public IReadOnlyList<StructuredFormCatalogOffer> Catalogs { get; }
    public IReadOnlyDictionary<string,IReadOnlyDictionary<string,string>> InitialValues { get; }
    /// <summary>r14 (task 9b): the texts of the first screen's data (the notice and each help); empty for another Flow.</summary>
    public IReadOnlyDictionary<string,string> Texts { get; init; } = new Dictionary<string,string>();
    /// <summary>r14 (task 9b): the booleans of the first screen's data (the notice shown and the twin of the sent document).</summary>
    public IReadOnlyDictionary<string,bool> Flags { get; init; } = new Dictionary<string,bool>();

    /// <summary>VC1-A (task 29): the footer of the Flow of a load («Cobranzas · prellenado»), up to Meta's limit; null without one.</summary>
    public string? Footer
    {
        get;
        init => field = value is null ? null : WhatsAppMessageLimits.Require(value, WhatsAppOutgoingMessage.MaxFooterLength, nameof(Footer));
    }

    public override WhatsAppMessagePurpose Purpose => WhatsAppMessagePurpose.Business;
    public override string SafeSummary => $"{Body} [{ButtonText}]";
}
