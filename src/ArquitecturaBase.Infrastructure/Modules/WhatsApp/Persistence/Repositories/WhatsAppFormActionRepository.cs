using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;
namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Persistence.Repositories;

internal sealed class WhatsAppFormActionRepository(ApplicationDbContext dbContext, IMessageOutbox outbox) : IWhatsAppFormActionRepository
{
    public async Task LockAsync(Guid runId, Guid recipientUserId, CancellationToken cancellationToken)
    {
        await dbContext.AcquireAdvisoryLocksAsync([WhatsAppLockKeys.FormAction(runId, recipientUserId)], cancellationToken);
        // Status may have been read in this scope before another host completed the send.
        foreach (var tracked in dbContext.ChangeTracker.Entries<WhatsAppOutgoingMessage>().Where(entry =>
            entry.Entity.Origin == WhatsAppMessageOrigin.FormAction && entry.Entity.RequestId == runId
            && entry.Entity.RecipientUserId == recipientUserId).ToArray())
            await tracked.ReloadAsync(cancellationToken);
    }
    public Task<WhatsAppOutgoingMessage?> GetByRunAsync(Guid runId, Guid recipientUserId, CancellationToken cancellationToken) =>
        dbContext.Set<WhatsAppOutgoingMessage>().SingleOrDefaultAsync(item => item.Origin == WhatsAppMessageOrigin.FormAction
            && item.RequestId == runId && item.RecipientUserId == recipientUserId, cancellationToken);
    public async Task<WhatsAppOutgoingMessage?> GetByRunForUpdateAsync(Guid runId, Guid recipientUserId, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();
        var rows = await dbContext.Set<WhatsAppOutgoingMessage>()
            .FromSql($"""SELECT * FROM "WhatsAppOutgoingMessages" WHERE "Origin" = 'FormAction' AND "RequestId" = {runId} AND "RecipientUserId" = {recipientUserId} FOR NO KEY UPDATE""")
            .ToListAsync(cancellationToken);
        var outgoing = rows.SingleOrDefault();
        // A preceding status lookup may have left an older tracked instance in this scope.
        if (outgoing is not null) await dbContext.Entry(outgoing).ReloadAsync(cancellationToken);
        return outgoing;
    }
    public async Task<WhatsAppContact?> GetContactForUpdateAsync(Guid recipientUserId, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();
        var rows = await dbContext.Set<WhatsAppContact>()
            .FromSql($"""SELECT * FROM "WhatsAppContacts" WHERE "UserId" = {recipientUserId} FOR NO KEY UPDATE""")
            .ToListAsync(cancellationToken);
        return rows.SingleOrDefault();
    }
    public async Task<IReadOnlyList<WhatsAppMessage>> ListTapsAsync(Guid contactId, IReadOnlyCollection<Guid> tapIds, CancellationToken cancellationToken) =>
        tapIds.Count == 0 ? [] : await dbContext.Set<WhatsAppMessage>()
            .Where(message => tapIds.Contains(message.Id) && message.ContactId == contactId && message.Direction == WhatsAppMessageDirection.Inbound)
            .ToListAsync(cancellationToken);
    public void Add(WhatsAppOutgoingMessage outgoing)
    {
        // ADR 0039 (MW2d, H11): the notice of a rule wakes the outgoing of its contact with the same unit of work.
        dbContext.Set<WhatsAppOutgoingMessage>().Add(outgoing);
        outbox.Publish(new WhatsAppOutgoingPending(outgoing.ContactId));
    }
}
