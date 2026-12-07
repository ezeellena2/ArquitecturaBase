using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Persistence.Readers;

/// <summary>ADR 0039 (MW2d): la cola de la salida de cada contacto, por el índice de su estado. Sólo observa.</summary>
internal sealed class WhatsAppOutgoingQueueReader(ApplicationDbContext db) : IWhatsAppOutgoingQueueReader
{
    public async Task<DateTime?> FindNextDispatchAtAsync(Guid contactId, CancellationToken cancellationToken)
    {
        var outgoing = db.Set<WhatsAppOutgoingMessage>().AsNoTracking().Where(item => item.ContactId == contactId);

        // Un envío en curso retiene el chat hasta que termina o, si su copia se cayó, hasta que se recupera.
        var startedAtUtc = await outgoing.Where(item => item.State == WhatsAppOutgoingMessageState.Sending)
            .MinAsync(item => item.StartedAtUtc, cancellationToken);
        if (startedAtUtc is { } started)
        {
            return started + WhatsAppDispatchPacing.SendingLimit;
        }

        // H7: la cabeza del chat sale después de su próximo intento, y nunca antes del ritmo de la persona.
        var head = await outgoing.Where(item => item.State == WhatsAppOutgoingMessageState.Pending)
            .OrderBy(item => item.RequestedAtUtc).ThenBy(item => item.Id)
            .Select(item => new { item.RequestedAtUtc, item.NextAttemptAtUtc })
            .FirstOrDefaultAsync(cancellationToken);
        if (head is null)
        {
            return null;
        }

        var lastDispatchAtUtc = await db.Set<WhatsAppContact>().AsNoTracking().Where(contact => contact.Id == contactId)
            .Select(contact => contact.LastDispatchAtUtc).SingleOrDefaultAsync(cancellationToken);
        return Latest(Latest(head.RequestedAtUtc, head.NextAttemptAtUtc), lastDispatchAtUtc + WhatsAppDispatchPacing.RecipientWait);
    }

    public async Task<IReadOnlyList<Guid>> ListAwaitingContactsAsync(IReadOnlyCollection<Guid> excluded, int limit, CancellationToken cancellationToken) =>
        await db.Set<WhatsAppOutgoingMessage>().AsNoTracking()
            .Where(item => (item.State == WhatsAppOutgoingMessageState.Pending || item.State == WhatsAppOutgoingMessageState.Sending)
                && !excluded.Contains(item.ContactId))
            .Select(item => item.ContactId).Distinct().OrderBy(contactId => contactId).Take(limit)
            .ToListAsync(cancellationToken);

    private static DateTime Latest(DateTime current, DateTime? candidate) => candidate is { } later && later > current ? later : current;
}
