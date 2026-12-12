using System.Linq.Expressions;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Persistence.Readers;
internal sealed class WhatsAppFlowSessionReader(ApplicationDbContext dbContext, TimeProvider timeProvider) : IWhatsAppFlowSessionReader
{
    public async Task<IReadOnlyList<WhatsAppPendingFlowReplyRow>> ListPendingFlowRepliesAsync(int limit, CancellationToken cancellationToken) =>
        await PendingFlowReplies()
            .Where(RetryDueAt(timeProvider.GetUtcNow().UtcDateTime))
            .OrderBy(message => message.OccurredAtUtc).ThenBy(message => message.Id).Take(limit)
            .Select(message => new WhatsAppPendingFlowReplyRow(message.WaMessageId, message.ContactId!.Value,
                message.OccurredAtUtc, message.ProtectedFlowResponse!))
            .ToListAsync(cancellationToken);

    // ADR 0039 (MW2a): the pending replies are of every contact, so they come grouped by failures (a few rows whatever the backlog),
    // and the scale of WhatsAppAcquisitionRetry says when the oldest first failure of each group is due, as RetryDueAt asks in SQL.
    public async Task<DateTime?> FindNextFlowReplyAttemptAtAsync(DateTime nowUtc, CancellationToken cancellationToken)
    {
        var waiting = await PendingFlowReplies()
            .GroupBy(message => new { message.FlowReplyFailureCount, Failed = message.FlowReplyFirstFailureAtUtc != null })
            .Select(group => new { group.Key.FlowReplyFailureCount, FirstFailureAtUtc = group.Min(message => message.FlowReplyFirstFailureAtUtc) })
            .ToListAsync(cancellationToken);
        return waiting.Count == 0 ? null
            : waiting.Min(row => WhatsAppAcquisitionRetry.NextAttemptAtUtc(row.FirstFailureAtUtc, row.FlowReplyFailureCount, nowUtc));
    }

    private IQueryable<WhatsAppMessage> PendingFlowReplies() => dbContext.Set<WhatsAppMessage>().AsNoTracking()
        .Where(message => message.Direction == WhatsAppMessageDirection.Inbound
            && message.Kind == WhatsAppMessageKind.FlowReply && message.ProcessedAtUtc == null
            && message.ContactId != null && message.ProtectedFlowResponse != null);

    internal static Expression<Func<WhatsAppMessage, bool>> RetryDueAt(DateTime nowUtc) => message =>
        message.FlowReplyFirstFailureAtUtc == null || message.FlowReplyFirstFailureAtUtc.Value.AddSeconds(
            message.FlowReplyFailureCount <= 1 ? 30 : message.FlowReplyFailureCount == 2 ? 90
            : message.FlowReplyFailureCount == 3 ? 210 : message.FlowReplyFailureCount == 4 ? 450 : message.FlowReplyFailureCount == 5 ? 930 : message.FlowReplyFailureCount == 6 ? 1890 : message.FlowReplyFailureCount == 7 ? 3810 : 3810 + (message.FlowReplyFailureCount - 7) * 3600) <= nowUtc;

    public Task<WhatsAppFormBindingRow?> FindBindingAsync(Guid definitionId, Guid versionId, string culture, CancellationToken cancellationToken) =>
        (from binding in dbContext.Set<WhatsAppFlowBinding>().AsNoTracking()
         join operation in dbContext.Set<WhatsAppFlowOperation>() on binding.OperationId equals operation.Id
         where operation.DefinitionId == definitionId && operation.VersionId == versionId && binding.VersionId == versionId
             && binding.Culture == culture && binding.State == WhatsAppFlowPublicationState.Published && binding.MetaFlowId != null
         select new WhatsAppFormBindingRow(binding.Id, operation.Id, operation.NeutralOperationId, operation.DefinitionId,
             binding.VersionId, binding.Culture, binding.TechnicalName, binding.MetaFlowId!, binding.ProtectedProjection, operation.ProtectedManifest))
        .SingleOrDefaultAsync(cancellationToken);
    public Task<WhatsAppFormDispatchRow?> FindDispatchAsync(Guid outgoingId, CancellationToken cancellationToken) =>
        (from outgoing in dbContext.Set<WhatsAppOutgoingMessage>().AsNoTracking()
         join session in dbContext.Set<WhatsAppFlowSession>() on outgoing.FlowSessionId equals (Guid?)session.Id
         join contact in dbContext.Set<WhatsAppContact>() on outgoing.ContactId equals contact.Id
         join binding in dbContext.Set<WhatsAppFlowBinding>() on session.BindingId equals binding.Id
         // The Flow of a send, and since W1-A also its location request and «Seguir sin ubicación», which the guard checks alike.
         where outgoing.Id == outgoingId && (outgoing.Kind == WhatsAppOutgoingMessageKind.Flow || outgoing.Kind == WhatsAppOutgoingMessageKind.FlowTemplate
                 || outgoing.Kind == WhatsAppOutgoingMessageKind.LocationRequest
                 || outgoing.Kind == WhatsAppOutgoingMessageKind.QuickReplies)
             && outgoing.ContactId == session.ContactId && outgoing.OperatorUserId == session.OperatorUserId && outgoing.Origin == session.Origin && binding.VersionId == session.VersionId
         select new WhatsAppFormDispatchRow(outgoing.Id, session.Id, session.TokenHash, session.ContactId, contact.WaId, session.UserId, session.OperatorUserId,
             session.DefinitionId, session.VersionId, session.BindingId, session.Culture, session.ProtectedPayload, session.ExpiresAtUtc,
             outgoing.State, outgoing.Body, contact.Mode, contact.ModeRevision, contact.LastInboundAtUtc)
         { Origin=session.Origin, ProtectedAssistantContent=session.ProtectedAssistantContent, AssistantContentExpiresAtUtc=session.AssistantContentExpiresAtUtc,
           BindingOperationId=binding.OperationId, ProtectedProjection=binding.ProtectedProjection,
           IsResend=outgoing.IsResend, IsTemplate=outgoing.Kind == WhatsAppOutgoingMessageKind.FlowTemplate,
           ProtectedSharedValues=session.ProtectedSharedValues, TookShared=session.SharedContentJson != null,
           CaptureState=session.CaptureState, Footer=outgoing.Footer,
           HasReply=dbContext.Set<WhatsAppMessage>().Any(reply=>reply.FlowSessionId==session.Id && reply.Direction==WhatsAppMessageDirection.Inbound
               && reply.Kind==WhatsAppMessageKind.FlowReply) })
        .SingleOrDefaultAsync(cancellationToken);

    public Task<WhatsAppFlowReplySessionRow?> FindReplySessionAsync(Guid contactId, string tokenHash, CancellationToken cancellationToken) =>
        (from session in dbContext.Set<WhatsAppFlowSession>().AsNoTracking()
         join contact in dbContext.Set<WhatsAppContact>().AsNoTracking() on session.ContactId equals contact.Id
         join account in dbContext.Users.AsNoTracking() on contact.UserId equals (Guid?)account.Id into accounts
         from account in accounts.DefaultIfEmpty()
         join binding in dbContext.Set<WhatsAppFlowBinding>().AsNoTracking()
             on new { session.BindingId, session.VersionId } equals new { BindingId = binding.Id, binding.VersionId }
         join operation in dbContext.Set<WhatsAppFlowOperation>().AsNoTracking() on binding.OperationId equals operation.Id
         where session.ContactId == contactId && session.TokenHash == tokenHash
         select new WhatsAppFlowReplySessionRow(session.Id, session.ContactId, session.UserId,
             session.DefinitionId, session.VersionId, binding.Id, operation.Id, binding.Culture,
             binding.ProtectedProjection, session.Prefix, session.TokenHash, session.ProtectedPayload,
             session.ExpiresAtUtc, session.LinkRevision == contact.LinkRevision && account != null
                 && account.Id == session.UserId && account.IsActive, session.CaptureState, session.CaptureErrorCode, session.OperatorUserId, session.RejectedQuestion)
         { Origin=session.Origin, ProtectedAssistantContent=session.ProtectedAssistantContent, AssistantContentExpiresAtUtc=session.AssistantContentExpiresAtUtc,
           LocationState=session.LocationState, LocationLatitude=session.LocationLatitude, LocationLongitude=session.LocationLongitude })
        .SingleOrDefaultAsync(cancellationToken);

    // W1-A: a location sent after the send existed resolves it; a tap, only the send it names, so an old tap never keeps a contact pending.
    public async Task<IReadOnlyList<Guid>> ListContactsWithPendingLocationsAsync(IReadOnlyCollection<Guid> excluded, int limit, DateTime nowUtc,
        CancellationToken cancellationToken) =>
        await dbContext.Set<WhatsAppFlowSession>().AsNoTracking()
            .Where(session => session.LocationState == WhatsAppFlowLocationState.Requested && session.CaptureState == WhatsAppFlowCaptureState.Pending
                && session.ExpiresAtUtc > nowUtc && !excluded.Contains(session.ContactId)
                && dbContext.Set<WhatsAppMessage>().Any(message => message.ContactId == session.ContactId
                    && message.Direction == WhatsAppMessageDirection.Inbound && message.FlowSessionId == null && message.OccurredAtUtc >= session.CreatedAtUtc
                    && (message.Kind == WhatsAppMessageKind.Location
                        || message.Kind == WhatsAppMessageKind.ButtonReply && message.ReplyId == WhatsAppFlowLocationReply.Prefix + session.Id.ToString())))
            .Select(session => session.ContactId).Distinct().Take(limit)
            .ToListAsync(cancellationToken);
}
