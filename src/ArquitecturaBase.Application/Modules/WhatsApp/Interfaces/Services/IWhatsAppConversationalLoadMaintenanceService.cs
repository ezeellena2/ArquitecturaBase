using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

/// <summary>AB-338: what ends a load without the person, one unit of work each.</summary>
public interface IWhatsAppConversationalLoadMaintenanceService
{
    /// <summary>CC-D9: an operator who can take the conversation discards its paused load, with the revision they saw (409).</summary>
    Task<Result> DiscardAsync(DiscardWhatsAppConversationalLoadRequest request, CancellationToken cancellationToken);

    /// <summary>CC-D8: a batch of conversations whose load ran out of time, oldest first.</summary>
    Task<IReadOnlyList<Guid>> ListExpiredAsync(CancellationToken cancellationToken);

    /// <summary>CC-D8: the load of a conversation whose time ran out, without telling anyone: the notice goes when the person writes again.</summary>
    Task<Result<bool>> ExpireAsync(Guid contactId, CancellationToken cancellationToken);
}
