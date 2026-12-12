using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

public interface IWhatsAppChatResumeService
{
    Task<Result<WhatsAppChatTemplatePreviewResponse>> PreviewAsync(Guid contactId, CancellationToken ct);
    Task<Result<WhatsAppOutgoingMessageResponse>> SendAsync(ResumeWhatsAppChatRequest request, CancellationToken ct);
}
