using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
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
            })]);
    }

    public async Task<WhatsAppChatLoadMarksRow> FindMarksAsync(Guid contactId, IReadOnlyCollection<Guid> messageIds,
        CancellationToken cancellationToken)
    {
        var rows = await Messages(contactId).Where(message => messageIds.Contains(message.Id)
                && message.Direction == WhatsAppMessageDirection.Inbound && message.ReplyId != null
                && EF.Functions.Like(message.ReplyId, WhatsAppConversationalLoadReplyCodec.Prefix.Replace("_", "\\_") + "%", "\\"))
            .Select(message => new { message.Id, message.ReplyId, message.OccurredAtUtc }).ToListAsync(cancellationToken);
        var taps = new List<(Guid MessageId, Guid LoadId, long Revision, string Action, DateTime AtUtc)>();
        foreach (var row in rows)
            if (WhatsAppConversationalLoadReplyCodec.TryParse(row.ReplyId, out var loadId, out var revision, out var action))
                taps.Add((row.Id, loadId, revision, action, row.OccurredAtUtc));
        if (taps.Count == 0) return new([], []);

        var loadIds = taps.Select(tap => tap.LoadId).Distinct().ToArray();
        var loads = (await Loads().Where(load => load.ContactId == contactId && loadIds.Contains(load.Id)).ToListAsync(cancellationToken))
            .ToDictionary(load => load.Id);
        var modes = await db.Set<WhatsAppModeChange>().AsNoTracking().Where(change => change.ContactId == contactId)
            .OrderBy(change => change.ModeRevision).Select(change => new { change.Mode, change.ChangedAtUtc }).ToListAsync(cancellationToken);
        var confirming = await ConfirmingTapsAsync(contactId, loads.Values, cancellationToken);

        var paused = new List<WhatsAppChatLoadPausedTapRow>();
        var saved = new List<WhatsAppChatLoadSavedTapRow>();
        foreach (var tap in taps)
        {
            if (!loads.TryGetValue(tap.LoadId, out var load)) continue;
            if (confirming.TryGetValue(load.Id, out var confirmed) && confirmed == tap.MessageId)
            {
                saved.Add(new(tap.MessageId, load.ReceiptId, tap.AtUtc));
                continue;
            }
            // CC-D9: a person had the conversation when it arrived, and the load had not ended.
            var mode = modes.LastOrDefault(change => change.ChangedAtUtc <= tap.AtUtc)?.Mode;
            if (mode == WhatsAppConversationMode.Manual && (load.FinishedAtUtc is null || tap.AtUtc < load.FinishedAtUtc))
                paused.Add(new(tap.MessageId, tap.Revision == load.Revision ? load.ReceiptIssuedAtUtc : null));
        }
        return new(paused, saved);
    }

    // The tap that confirmed each saved load: the last «Confirmar» of its revision before it ended.
    private async Task<Dictionary<Guid, Guid>> ConfirmingTapsAsync(Guid contactId, IEnumerable<WhatsAppConversationalLoad> loads,
        CancellationToken cancellationToken)
    {
        var confirmed = loads.Where(load => load.State == WhatsAppConversationalLoadState.Confirmed)
            .ToDictionary(load => WhatsAppConversationalLoadReplyCodec.Encode(load.Id, load.Revision, WhatsAppConversationalLoadReplyCodec.Confirm));
        if (confirmed.Count == 0) return [];
        var replyIds = confirmed.Keys.ToArray();
        var taps = await Messages(contactId).Where(message => message.Direction == WhatsAppMessageDirection.Inbound
                && message.ReplyId != null && replyIds.Contains(message.ReplyId))
            .Select(message => new { message.Id, ReplyId = message.ReplyId!, message.OccurredAtUtc, message.InboundSequence })
            .ToListAsync(cancellationToken);
        return taps.Where(tap => tap.OccurredAtUtc <= confirmed[tap.ReplyId].FinishedAtUtc)
            .GroupBy(tap => confirmed[tap.ReplyId].Id)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(tap => tap.InboundSequence).First().Id);
    }
}
