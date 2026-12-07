namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;

/// <summary>La cola de la salida por contacto (ADR 0039, MW2d): cuándo vuelve uno y quiénes tienen algo esperando.</summary>
public interface IWhatsAppOutgoingQueueReader
{
    /// <summary>
    /// Cuándo puede salir el próximo envío del contacto: la cabeza de su chat después del ritmo de la persona
    /// (<see cref="Models.WhatsAppDispatchPacing.RecipientWait"/>) y de su próximo intento (H7), o la recuperación de un envío que
    /// quedó en curso (<see cref="Models.WhatsAppDispatchPacing.SendingLimit"/>); null si no le queda nada.
    /// </summary>
    Task<DateTime?> FindNextDispatchAtAsync(Guid contactId, CancellationToken cancellationToken);

    /// <summary>Hasta <paramref name="limit"/> contactos con un envío pendiente o en curso, fuera de <paramref name="excluded"/>.</summary>
    Task<IReadOnlyList<Guid>> ListAwaitingContactsAsync(IReadOnlyCollection<Guid> excluded, int limit, CancellationToken cancellationToken);
}
