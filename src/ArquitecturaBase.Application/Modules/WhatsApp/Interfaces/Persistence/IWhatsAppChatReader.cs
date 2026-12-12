using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;

public interface IWhatsAppChatReader
{
    /// <summary>
    /// The page's rows and, when another page follows, one row more (A2): the inbox says whether there is another page without
    /// counting every contact.
    /// </summary>
    Task<IReadOnlyList<WhatsAppChatRow>> ListChatsAsync(ListWhatsAppChatsRequest request, Guid operatorUserId, CancellationToken cancellationToken);
    Task<WhatsAppThreadRow?> FindThreadAsync(ListWhatsAppMessagesRequest request, Guid operatorUserId, CancellationToken cancellationToken);
    Task<WhatsAppOutgoingMessageRow?> FindOutgoingAsync(Guid contactId, Guid requestId, Guid operatorUserId, CancellationToken cancellationToken);
}
