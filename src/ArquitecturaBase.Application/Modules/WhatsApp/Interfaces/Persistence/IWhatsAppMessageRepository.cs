
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;

public interface IWhatsAppMessageRepository
{
    /// <summary>
    /// Pone en fila los avisos de estado de esos mensajes: sin esto, dos avisos simultáneos del mismo mensaje leen el
    /// mismo estado y el que guarda último gana, aunque sea el más viejo. Toma los locks siempre en el mismo orden, y
    /// después de los de <see cref="IWhatsAppContactRepository.LockAsync"/>. Exige la transacción de
    /// <see cref="IUnitOfWork.ExecuteInTransactionAsync{TResult}"/> y dura lo que ella; sin transacción lanza
    /// <see cref="InvalidOperationException"/>, también con la lista vacía.
    /// </summary>
    Task LockAsync(IReadOnlyCollection<string> waMessageIds, CancellationToken cancellationToken);

    /// <summary>Cuáles de esos ids ya están guardados, entrantes o salientes.</summary>
    Task<IReadOnlySet<string>> ListExistingIdsAsync(IReadOnlyCollection<string> waMessageIds, CancellationToken cancellationToken);

    /// <summary>Los mensajes salientes guardados con esos ids.</summary>
    Task<IReadOnlyList<WhatsAppMessage>> ListOutboundAsync(IReadOnlyCollection<string> waMessageIds, CancellationToken cancellationToken);

    /// <summary>
    /// Los contactos con mensajes entrantes pendientes, primero el que espera hace más, hasta <paramref name="limit"/>.
    /// Deja afuera los de <paramref name="excluded"/>: los que el procesador ya intentó en esta vuelta, así uno que
    /// falla o que tiene otra instancia no se vuelve a pedir una y otra vez.
    /// </summary>
    Task<IReadOnlyList<Guid>> ListContactsWithPendingInboundAsync(
        IReadOnlyCollection<Guid> excluded,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>Los mensajes entrantes pendientes del contacto, del más viejo al más nuevo.</summary>
    Task<IReadOnlyList<WhatsAppMessage>> ListPendingInboundAsync(Guid contactId, CancellationToken cancellationToken);
    Task<WhatsAppMessage?> GetInboundAsync(string waMessageId, CancellationToken cancellationToken);

    /// <summary>
    /// W1-A: las ubicaciones y los toques en «Seguir sin ubicación» del contacto que todavía no resolvieron un envío, recibidos desde
    /// <paramref name="sinceUtc"/>, en el orden en que llegaron. Exige el lock del contacto.
    /// </summary>
    Task<IReadOnlyList<WhatsAppMessage>> ListLocationAnswersAsync(Guid contactId, DateTime sinceUtc, CancellationToken cancellationToken);

    void Add(WhatsAppMessage message);
    Task<WhatsAppDeliveryReceipt?> GetReceiptAsync(string waMessageId, CancellationToken cancellationToken);
    Task<IReadOnlyList<WhatsAppDeliveryReceipt>> ListReceiptsAsync(IReadOnlyCollection<string> waMessageIds, CancellationToken cancellationToken);
    void Add(WhatsAppDeliveryReceipt receipt);
}
