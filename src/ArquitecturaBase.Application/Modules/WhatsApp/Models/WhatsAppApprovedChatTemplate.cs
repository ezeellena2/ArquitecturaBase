using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.ValueObjects;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;

/// <summary>A fixed-body template approved in the installation's WhatsApp Business Account.</summary>
public sealed record WhatsAppApprovedChatTemplate(string Name, string Language, string Body, string ButtonText)
{
    [JsonIgnore]
    public string Revision => Convert.ToHexStringLower(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new[] { Name, Language, Body, ButtonText })));

    public override string ToString() => "WhatsAppApprovedChatTemplate { Content = [REDACTED] }";
}

public sealed record WhatsAppResumeTemplateMessage : WhatsAppOutboundMessage
{
    public WhatsAppResumeTemplateMessage(PhoneNumber to, WhatsAppApprovedChatTemplate template, string replyPayload) : base(to)
    {
        Template = template ?? throw new ArgumentNullException(nameof(template));
        ReplyPayload = WhatsAppMessageLimits.Require(replyPayload, WhatsAppReplyButton.MaxIdLength, nameof(replyPayload));
    }

    public WhatsAppApprovedChatTemplate Template { get; }
    public string ReplyPayload { get; }
    public override WhatsAppMessagePurpose Purpose => WhatsAppMessagePurpose.Business;
    public override string SafeSummary => Template.Body;
}
