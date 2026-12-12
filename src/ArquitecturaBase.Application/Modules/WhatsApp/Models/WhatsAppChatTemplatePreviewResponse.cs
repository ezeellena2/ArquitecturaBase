namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;

public sealed record WhatsAppChatTemplatePreviewResponse(string Body, string ButtonText, string Revision)
{
    public WhatsAppChatTemplatePreviewResponse(WhatsAppApprovedChatTemplate template) : this(template.Body, template.ButtonText, template.Revision) { }
    public override string ToString() => nameof(WhatsAppChatTemplatePreviewResponse);
}

public sealed record ResumeWhatsAppChatRequest(Guid ContactId, Guid RequestId, bool ConsentConfirmed, string? ExpectedTemplateRevision);
