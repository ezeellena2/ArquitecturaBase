using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;

public interface IWhatsAppAudioReader
{
    Task<IReadOnlyList<Guid>> ListPendingContactsAsync(IReadOnlyCollection<Guid> excluded, int limit, DateTime nowUtc, CancellationToken ct);

    /// <summary>
    /// ADR 0039: when the inbound round of the contact has to come back for a download that waits for its next attempt (now, if one is
    /// due already); null if none waits for one. A normalization in course does not count: its close wakes the contact.
    /// </summary>
    Task<DateTime?> FindNextAttemptAtAsync(Guid contactId, DateTime nowUtc, CancellationToken ct);
    Task<WhatsAppAudioSourceRow?> FindPendingAsync(Guid contactId, DateTime nowUtc, CancellationToken ct);
    Task<WhatsAppAudioSourceRow?> FindAsync(Guid contactId, Guid messageId, CancellationToken ct);
    Task<IReadOnlyList<string>> ListReferencedKeysAsync(IReadOnlyList<string> storageKeys, DateTime cutoffUtc, CancellationToken ct);
}
