using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

/// <summary>CC8-A (AB-338): «Ver la carga» of the operator's chat.</summary>
public interface IWhatsAppChatLoadService
{
    /// <summary>The questions of the load in course of the conversation; its values only with formrecords.read, read on every request.</summary>
    Task<Result<WhatsAppChatLoadDetailResponse>> GetAsync(Guid contactId, CancellationToken cancellationToken);
}
