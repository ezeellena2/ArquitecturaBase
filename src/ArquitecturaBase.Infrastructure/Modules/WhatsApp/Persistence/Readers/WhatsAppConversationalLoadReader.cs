using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Persistence.Readers;

internal sealed class WhatsAppConversationalLoadReader(ApplicationDbContext db) : IWhatsAppConversationalLoadReader
{
    private IQueryable<WhatsAppConversationalLoad> Loads() => db.Set<WhatsAppConversationalLoad>().AsNoTracking();

    // The values are encrypted (H16): the entity reads them back, and the row of the capture is made from it.
    public async Task<WhatsAppConversationalLoadCaptureRow?> FindConfirmingAsync(Guid contactId, CancellationToken cancellationToken) =>
        await Loads().Where(load => load.ContactId == contactId && load.State == WhatsAppConversationalLoadState.Confirming)
            .SingleOrDefaultAsync(cancellationToken) is { } load ? WhatsAppConversationalLoadCaptureRow.From(load) : null;

    public async Task<WhatsAppConversationalLoadRow?> FindActiveAsync(Guid contactId, CancellationToken cancellationToken) =>
        await (from load in Loads()
                join contact in db.Set<WhatsAppContact>().AsNoTracking() on load.ContactId equals contact.Id
                where load.ContactId == contactId && contact.UserId == load.ActorUserId && contact.LinkRevision == load.LinkRevision
                    && (load.State == WhatsAppConversationalLoadState.InProgress || load.State == WhatsAppConversationalLoadState.Paused
                        || load.State == WhatsAppConversationalLoadState.Confirming)
                select load)
            .SingleOrDefaultAsync(cancellationToken) is { } active ? WhatsAppConversationalLoadRow.From(active) : null;

    public async Task<IReadOnlyList<Guid>> ListConfirmingContactsAsync(IReadOnlyCollection<Guid> excluded, int limit, CancellationToken cancellationToken) =>
        await Loads().Where(load => load.State == WhatsAppConversationalLoadState.Confirming && !excluded.Contains(load.ContactId))
            .OrderBy(load => load.ContactId).Select(load => load.ContactId).Take(limit).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListExpiredContactsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
        // A receipt whose confirmation gave up keeps its sealed files and does not expire (ReceiptUncertain): the owner may have saved it.
        await Loads().Where(load => (load.State == WhatsAppConversationalLoadState.InProgress || load.State == WhatsAppConversationalLoadState.Paused)
                && load.ExpiresAtUtc <= nowUtc && load.ConfirmingFilesJson == null)
            .OrderBy(load => load.ExpiresAtUtc).ThenBy(load => load.Id).Select(load => load.ContactId).Take(limit).ToListAsync(cancellationToken);
}
