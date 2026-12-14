using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;

/// <summary>AB-338: what the steps of a load read outside their units of work.</summary>
public interface IWhatsAppConversationalLoadReader
{
    /// <summary>Rule 4: the conversation's load being confirmed, with what its capture repeats; null when none is.</summary>
    Task<WhatsAppConversationalLoadCaptureRow?> FindConfirmingAsync(Guid contactId, CancellationToken cancellationToken);

    /// <summary>E4: the conversation's active load (in course, paused or being confirmed), as its turn reads it; null when none is.</summary>
    Task<WhatsAppConversationalLoadRow?> FindActiveAsync(Guid contactId, CancellationToken cancellationToken) =>
        Task.FromResult<WhatsAppConversationalLoadRow?>(null);

    /// <summary>Rule 4: the conversations with a load being confirmed, so a restart repeats its capture (ADR 0039).</summary>
    Task<IReadOnlyList<Guid>> ListConfirmingContactsAsync(IReadOnlyCollection<Guid> excluded, int limit, CancellationToken cancellationToken);

    /// <summary>CC-D8: the conversations whose load in course or paused ran out of time at <paramref name="nowUtc"/>, oldest first.</summary>
    Task<IReadOnlyList<Guid>> ListExpiredContactsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken);
}
