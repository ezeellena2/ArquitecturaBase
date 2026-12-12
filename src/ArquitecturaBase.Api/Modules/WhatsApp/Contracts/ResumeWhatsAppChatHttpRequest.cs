namespace ArquitecturaBase.Api.Modules.WhatsApp.Contracts;

public sealed record ResumeWhatsAppChatHttpRequest(Guid RequestId, bool ConsentConfirmed, string? ExpectedTemplateRevision);
