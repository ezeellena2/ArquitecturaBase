using ArquitecturaBase.Application.Models.Notifications;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.LiveNotices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.LiveNotices;

/// <summary>
/// Observa cambios persistidos en las entidades del chat de WhatsApp dentro de la unidad de trabajo activa y los encola en
/// <see cref="LiveNoticeOutbox"/> al completarse cada <c>SaveChanges</c> (ADR 0043). Un savepoint fallido los descarta en
/// <c>SaveChangesFailed</c>, y un rollback del caso de uso los descarta en <c>UnitOfWork</c>.
/// </summary>
internal sealed class WhatsAppChatLiveNoticeInterceptor(LiveNoticeOutbox liveNotices) : SaveChangesInterceptor
{
    private readonly HashSet<Guid> _pendingContacts = [];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Collect(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Collect(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Flush(eventData.Context);
        return base.SavedChanges(eventData, result);
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Flush(eventData.Context);
        return base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        _pendingContacts.Clear();
        base.SaveChangesFailed(eventData);
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        _pendingContacts.Clear();
        return base.SaveChangesFailedAsync(eventData, cancellationToken);
    }

    private void Collect(DbContext? context)
    {
        _pendingContacts.Clear();
        if (!liveNotices.IsInTransaction || context?.Database.CurrentTransaction is null)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            var contactId = entry.Entity switch
            {
                WhatsAppContact contact => (Guid?)contact.Id,
                WhatsAppMessage message => message.ContactId,
                WhatsAppOutgoingMessage outgoing => outgoing.ContactId,
                WhatsAppReadState readState => readState.ContactId,
                WhatsAppModeChange modeChange => modeChange.ContactId,
                WhatsAppAssistantRequest assistantRequest => assistantRequest.ContactId,
                WhatsAppFlowSession flowSession => flowSession.ContactId,
                _ => null,
            };

            if (contactId is { } id && id != Guid.Empty)
            {
                _pendingContacts.Add(id);
            }
        }
    }

    private void Flush(DbContext? context)
    {
        if (_pendingContacts.Count == 0)
        {
            return;
        }

        if (liveNotices.IsInTransaction && context?.Database.CurrentTransaction is not null)
        {
            foreach (var contactId in _pendingContacts)
            {
                liveNotices.Publish(LiveNotice.Permitted(WhatsAppLiveNotices.Chat, contactId));
            }
        }

        _pendingContacts.Clear();
    }
}
