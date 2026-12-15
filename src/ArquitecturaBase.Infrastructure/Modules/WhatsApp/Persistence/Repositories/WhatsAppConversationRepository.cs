using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Persistence.Repositories;

internal sealed class WhatsAppConversationRepository(ApplicationDbContext dbContext, IMessageOutbox outbox) : IWhatsAppConversationRepository
{
    public async Task<WhatsAppContact?> GetForUpdateAsync(Guid contactId, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();
        // EF hands back the instance this scope already read, without refreshing it: one read before the lock and unchanged since is
        // reloaded, so the caller sees what the lock protects; one this unit of work already changed keeps its changes.
        var seen = dbContext.ChangeTracker.Entries<WhatsAppContact>().FirstOrDefault(entry => entry.Entity.Id == contactId);
        var rows = await dbContext.Set<WhatsAppContact>()
            .FromSql($"""SELECT * FROM "WhatsAppContacts" WHERE "Id" = {contactId} FOR NO KEY UPDATE""")
            .ToListAsync(cancellationToken);
        if (seen is { State: EntityState.Unchanged }) await seen.ReloadAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    // AB-338: the row of a load, after the lock of its contact; one this scope read before and did not change is reloaded.
    public Task<WhatsAppConversationalLoad?> GetActiveLoadAsync(Guid contactId, CancellationToken cancellationToken) =>
        LoadAsync(dbContext.Set<WhatsAppConversationalLoad>().FromSql($"""
            SELECT * FROM "WhatsAppConversationalLoads"
            WHERE "ContactId" = {contactId} AND "State" IN ('InProgress', 'Paused', 'Confirming')
            FOR NO KEY UPDATE
            """), cancellationToken);

    public Task<WhatsAppConversationalLoad?> GetLoadAsync(Guid contactId, Guid loadId, CancellationToken cancellationToken) =>
        LoadAsync(dbContext.Set<WhatsAppConversationalLoad>().FromSql($"""
            SELECT * FROM "WhatsAppConversationalLoads" WHERE "Id" = {loadId} AND "ContactId" = {contactId} FOR NO KEY UPDATE
            """), cancellationToken);

    private async Task<WhatsAppConversationalLoad?> LoadAsync(IQueryable<WhatsAppConversationalLoad> query, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();
        var load = (await query.ToListAsync(cancellationToken)).SingleOrDefault();
        if (load is not null && dbContext.Entry(load).State == EntityState.Unchanged) await dbContext.Entry(load).ReloadAsync(cancellationToken);
        return load;
    }

    public Task<WhatsAppReadState?> GetReadStateAsync(Guid contactId, Guid operatorUserId, CancellationToken cancellationToken) =>
        dbContext.Set<WhatsAppReadState>().SingleOrDefaultAsync(item => item.ContactId == contactId && item.OperatorUserId == operatorUserId, cancellationToken);

    public Task<WhatsAppOutgoingMessage?> GetByRequestAsync(Guid contactId, Guid operatorUserId, Guid requestId, CancellationToken cancellationToken) =>
        dbContext.Set<WhatsAppOutgoingMessage>().SingleOrDefaultAsync(item =>
            item.ContactId == contactId && item.OperatorUserId == operatorUserId && item.RequestId == requestId, cancellationToken);

    public async Task<WhatsAppOutgoingMessage?> GetOutgoingAsync(Guid outgoingId, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();
        var rows = await dbContext.Set<WhatsAppOutgoingMessage>()
            .FromSql($"""SELECT * FROM "WhatsAppOutgoingMessages" WHERE "Id" = {outgoingId} FOR NO KEY UPDATE""")
            .ToListAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    public Task<bool> ExistsUnresolvedOutgoingAsync(Guid contactId, CancellationToken cancellationToken) =>
        dbContext.Set<WhatsAppOutgoingMessage>().AnyAsync(item => item.ContactId == contactId && item.Origin == WhatsAppMessageOrigin.Conversation
            && (item.State == WhatsAppOutgoingMessageState.Pending || item.State == WhatsAppOutgoingMessageState.Sending
                || item.State == WhatsAppOutgoingMessageState.Uncertain), cancellationToken);

    public async Task<IReadOnlyList<WhatsAppAssistantRequest>> ListPendingAutomaticRequestsAsync(Guid contactId, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();
        return await dbContext.Set<WhatsAppAssistantRequest>().Where(item => item.ContactId == contactId
            && item.Kind == WhatsAppAssistantRequestKind.Automatic && item.State == WhatsAppAssistantRequestState.Pending)
            .OrderBy(item => item.CreatedAtUtc).ThenBy(item => item.Id).ToListAsync(cancellationToken);
    }

    public Task<bool> ExistsStartedAssistantMessageAsync(Guid contactId, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();
        return dbContext.Set<WhatsAppOutgoingMessage>().AnyAsync(item => item.ContactId == contactId
            && item.Origin == WhatsAppMessageOrigin.Assistant && item.State == WhatsAppOutgoingMessageState.Sending
            && item.MessageEffectStartedAtUtc.HasValue, cancellationToken);
    }

    public async Task<WhatsAppOutgoingMessage?> GetNextPendingAsync(Guid contactId, DateTime nowUtc, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();
        // ADR 0039 (MW2d): the contact of the notice before its outgoing row, as Mark and Complete take them; it waits for whoever
        // holds it, so a round never mistakes a contact taken for a moment for one with nothing to send.
        var contact = (await dbContext.Set<WhatsAppContact>()
            .FromSql($"""SELECT * FROM "WhatsAppContacts" WHERE "Id" = {contactId} FOR NO KEY UPDATE""")
            .ToListAsync(cancellationToken)).SingleOrDefault();
        if (contact is null) return null;
        // H23: a contact with a send in progress is not taken again; H7: a head that waits for its next attempt holds the chat, so
        // nothing overtakes it. Within a chat the order stays, whatever the mark.
        var rows = await dbContext.Set<WhatsAppOutgoingMessage>()
            .FromSql($"""
                SELECT * FROM "WhatsAppOutgoingMessages" WHERE "ContactId" = {contactId} AND "State" = 'Pending'
                  AND NOT EXISTS (SELECT 1 FROM "WhatsAppOutgoingMessages" AS s WHERE s."ContactId" = {contactId}
                    AND (s."State" = 'Sending' OR s."State" = 'Pending' AND s."NextAttemptAtUtc" > {nowUtc}))
                ORDER BY "RequestedAtUtc", "Id" LIMIT 1 FOR NO KEY UPDATE
                """)
            .ToListAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    public async Task<IReadOnlyList<WhatsAppOutgoingMessage>> ListExpiredSendingAsync(Guid contactId, DateTime cutoffUtc, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();
        return await dbContext.Set<WhatsAppOutgoingMessage>()
            .FromSql($"""
                SELECT * FROM "WhatsAppOutgoingMessages" WHERE "ContactId" = {contactId} AND "State" = 'Sending' AND "StartedAtUtc" <= {cutoffUtc}
                ORDER BY "Id" FOR NO KEY UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);
    }

    public void Add(WhatsAppReadState state) => dbContext.Set<WhatsAppReadState>().Add(state);
    public void Add(WhatsAppConversationalLoad load) => dbContext.Set<WhatsAppConversationalLoad>().Add(load);
    public void Add(WhatsAppOutgoingMessage outgoing)
    {
        // ADR 0039 (MW2d, H11): the outgoing of the contact hears of the send in the same unit of work: whoever adds one cannot forget it.
        dbContext.Set<WhatsAppOutgoingMessage>().Add(outgoing);
        outbox.Publish(new WhatsAppOutgoingPending(outgoing.ContactId));
    }
}
