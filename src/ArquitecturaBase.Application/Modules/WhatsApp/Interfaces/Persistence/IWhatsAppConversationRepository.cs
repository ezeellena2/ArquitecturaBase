using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;

public interface IWhatsAppConversationRepository
{
    Task<WhatsAppContact?> GetForUpdateAsync(Guid contactId, CancellationToken cancellationToken);
    Task<WhatsAppReadState?> GetReadStateAsync(Guid contactId, Guid operatorUserId, CancellationToken cancellationToken);
    Task<WhatsAppOutgoingMessage?> GetByRequestAsync(Guid contactId, Guid operatorUserId, Guid requestId, CancellationToken cancellationToken);
    Task<WhatsAppOutgoingMessage?> GetOutgoingAsync(Guid outgoingId, CancellationToken cancellationToken);
    Task<bool> ExistsUnresolvedOutgoingAsync(Guid contactId, CancellationToken cancellationToken);
    Task<IReadOnlyList<WhatsAppAssistantRequest>> ListPendingAutomaticRequestsAsync(Guid contactId, CancellationToken cancellationToken);
    Task<bool> ExistsStartedAssistantMessageAsync(Guid contactId, CancellationToken cancellationToken);
    /// <summary>
    /// ADR 0039 (MW2d): the head of the contact's chat that can go out at <paramref name="nowUtc"/>, with the contact locked first
    /// (it waits for whoever holds it). A contact with a send in progress (H23), or whose head waits for its next attempt (H7), gives
    /// nothing; the pace of the person (<see cref="Models.WhatsAppDispatchPacing.RecipientWait"/>) is the round's and the turn's.
    /// Within a chat the order stays.
    /// </summary>
    Task<WhatsAppOutgoingMessage?> GetNextPendingAsync(Guid contactId, DateTime nowUtc, CancellationToken cancellationToken);
    Task<IReadOnlyList<WhatsAppOutgoingMessage>> ListExpiredSendingAsync(Guid contactId, DateTime cutoffUtc, CancellationToken cancellationToken);
    void Add(WhatsAppReadState state);
    void Add(WhatsAppOutgoingMessage outgoing);
}
