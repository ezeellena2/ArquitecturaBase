using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;

/// <summary>CC8-A (AB-338): what the operator's chat reads of the loads of a conversation.</summary>
public interface IWhatsAppChatLoadReader
{
    /// <summary>
    /// The load in course, paused or being confirmed of the conversation; null when there is none or its time ran out, also before
    /// the retention marks it.
    /// </summary>
    Task<WhatsAppChatLoadRow?> FindActiveAsync(Guid contactId, DateTime nowUtc, CancellationToken cancellationToken);

    /// <summary>What the loads left in these messages of the conversation: taps while paused and taps that saved a response.</summary>
    Task<WhatsAppChatLoadMarksRow> FindMarksAsync(Guid contactId, IReadOnlyCollection<Guid> messageIds, CancellationToken cancellationToken);
}
