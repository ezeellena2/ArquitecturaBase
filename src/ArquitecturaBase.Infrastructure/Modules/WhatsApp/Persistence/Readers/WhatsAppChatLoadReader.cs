using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Persistence.Readers;

internal sealed class WhatsAppChatLoadReader(ApplicationDbContext db) : IWhatsAppChatLoadReader
{
    private IQueryable<WhatsAppConversationalLoad> Loads() => db.Set<WhatsAppConversationalLoad>().AsNoTracking();

    private IQueryable<WhatsAppMessage> Messages(Guid contactId) =>
        db.Set<WhatsAppMessage>().AsNoTracking().Where(message => message.ContactId == contactId);

    public async Task<WhatsAppChatLoadRow?> FindActiveAsync(Guid contactId, DateTime nowUtc, CancellationToken cancellationToken)
    {
        // The values are encrypted (H16): the entity reads them back.
        var load = await Loads().Where(load => load.ContactId == contactId && (load.State == WhatsAppConversationalLoadState.InProgress
                || load.State == WhatsAppConversationalLoadState.Paused || load.State == WhatsAppConversationalLoadState.Confirming))
            .SingleOrDefaultAsync(cancellationToken);
        if (load is null || load.State != WhatsAppConversationalLoadState.Confirming && !load.ReceiptUncertain && load.ExpiresAtUtc <= nowUtc)
            return null;
        var files = load.Files;
        var ids = files.Select(file => file.MessageId).ToArray();
        var messages = ids.Length == 0 ? [] : await Messages(contactId).Where(message => ids.Contains(message.Id))
            .Select(message => new { message.Id, message.DocumentFileName, message.DocumentContentType, message.OccurredAtUtc })
            .ToDictionaryAsync(message => message.Id, cancellationToken);
        return new(load.Id, load.DefinitionId, load.VersionId, load.ActorUserId, load.Revision, load.State, load.CreatedAtUtc,
            load.ExpiresAtUtc, load.ReceiptUncertain, load.Values, [.. files.Select(file =>
            {
                var message = messages.GetValueOrDefault(file.MessageId);
                var photo = message?.DocumentContentType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                    ?? string.Equals(file.Type, "photo", StringComparison.Ordinal);
                return new WhatsAppChatLoadFileRow(file.FieldId, file.Position, photo || message?.DocumentFileName is null,
                    message?.DocumentFileName, message?.OccurredAtUtc ?? load.CreatedAtUtc);
            })], load.ReviewFieldIds)
        {
            DefaultFieldIds = load.DefaultFieldIds,
        };
    }
}
