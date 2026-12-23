using System.Linq.Expressions;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Readers;

internal sealed class HelpdeskRequestReader(ApplicationDbContext dbContext) : IHelpdeskRequestReader, IHelpdeskDispatchQueueReader
{
    // The orders of the design: the ticket by its whole number (empty last in both directions, by ApplySort), the type with
    // «Mejora» before «Problema» and the state as the person sees it (Sending, Received, In progress, Resolved, Failed).
    private static readonly IReadOnlyDictionary<string, Expression<Func<HelpdeskRequest, object?>>> SortMap =
        new Dictionary<string, Expression<Func<HelpdeskRequest, object?>>>(StringComparer.OrdinalIgnoreCase)
        {
            ["ticketNumber"] = request => request.TicketNumber,
            ["createdAtUtc"] = request => request.CreatedAtUtc,
            ["type"] = request => request.Type == HelpdeskRequestType.Improvement ? 0 : 1,
            ["title"] = request => request.Title,
            ["requesterName"] = request => request.RequesterName,
            ["state"] = request => request.State == HelpdeskRequestState.Sending ? 0
                : request.State == HelpdeskRequestState.Failed ? 4
                : request.TicketStatus == HelpdeskTicketStatus.InProgress ? 2
                : request.TicketStatus == HelpdeskTicketStatus.Done ? 3
                : request.TicketStatus == HelpdeskTicketStatus.Deleted ? 5 : 1,
        };

    private static readonly SortDescriptor DefaultSort = new("createdAtUtc", Descending: true);

    public async Task<HelpdeskRequestResponse?> FindAsync(Guid requestId, CancellationToken cancellationToken)
    {
        var row = await dbContext.Set<HelpdeskRequest>().AsNoTracking()
            .Where(request => request.Id == requestId)
            .Select(request => new { request.Id, request.TicketKey, request.Type, request.Title, request.CreatedAtUtc, request.State })
            .SingleOrDefaultAsync(cancellationToken);
        return row is null
            ? null
            : new HelpdeskRequestResponse(row.Id, row.TicketKey, HelpdeskRequestCodes.Of(row.Type), row.Title, row.CreatedAtUtc,
                HelpdeskRequestCodes.Of(row.State));
    }

    // The state the person sees (HelpdeskRequestCodes.Shown), as a condition of the list: before it is received, the one of the sending;
    // after, the one of its ticket, where one without a query yet is «Recibido».
    private static Expression<Func<HelpdeskRequest, bool>> ShownAs(string state) => state switch
    {
        HelpdeskRequestCodes.Sending => row => row.State == HelpdeskRequestState.Sending,
        HelpdeskRequestCodes.Failed => row => row.State == HelpdeskRequestState.Failed,
        HelpdeskRequestCodes.Received => row => row.State == HelpdeskRequestState.Received
            && (row.TicketStatus == null || row.TicketStatus == HelpdeskTicketStatus.ToDo),
        HelpdeskRequestCodes.InProgress => row => row.State == HelpdeskRequestState.Received && row.TicketStatus == HelpdeskTicketStatus.InProgress,
        HelpdeskRequestCodes.Resolved => row => row.State == HelpdeskRequestState.Received && row.TicketStatus == HelpdeskTicketStatus.Done,
        HelpdeskRequestCodes.Deleted => row => row.State == HelpdeskRequestState.Received && row.TicketStatus == HelpdeskTicketStatus.Deleted,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown shown state."),
    };

    public Task<PagedResult<HelpdeskRequestRow>> ListAsync(ListHelpdeskRequestsRequest request, Guid? requesterUserId,
        Guid viewerUserId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var query = dbContext.Set<HelpdeskRequest>().AsNoTracking();
        if (requesterUserId is { } requester)
        {
            // A system request (phase 6) belongs to no one: it only comes in «De todos», even for whoever follows it. The own and
            // the followed are two indexed reads joined by id: an OR between them reads the whole table (R1, AB-347).
            var own = dbContext.Set<HelpdeskRequest>().Where(row => row.RequesterUserId == requester).Select(row => row.Id);
            var followed = dbContext.Set<HelpdeskRequestFollower>().Where(follower => follower.UserId == requester).Select(follower => follower.RequestId);
            var visible = own.Concat(followed);
            query = query.Where(row => row.Origin != HelpdeskRequestOrigin.System && visible.Contains(row.Id));
        }

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim();
            var terms = HelpdeskRequest.SearchTermsOf(search);
            // Literal punctuation and short fragments retain the title match. Ordinary words use the GIN expression index.
            if (terms.Count == 0 || search.Any(character => !char.IsLetterOrDigit(character) && !char.IsWhiteSpace(character)))
            {
                var pattern = LikePatterns.Contains(search);
                query = query.Where(row => EF.Functions.ILike(row.Title, pattern, LikePatterns.EscapeCharacter));
            }
            else
            {
                var tsQuery = string.Join(" & ", terms.Select(term => term + ":*"));
                query = query.Where(row => EF.Functions.ToTsVector("simple", row.SearchText).Matches(EF.Functions.ToTsQuery("simple", tsQuery)));
            }
        }

        if (HelpdeskRequestCodes.TypeOf(request.Type) is { } type) query = query.Where(row => row.Type == type);
        query = query.WhereAny([.. request.States.Select(ShownAs)]);

        var sort = SortDescriptor.Parse(request.Sort);
        var ordered = sort is null || string.Equals(sort.Field, DefaultSort.Field, StringComparison.OrdinalIgnoreCase)
            ? sort is { Descending: false }
                ? query.OrderBy(row => row.CreatedAtUtc).ThenBy(row => row.Id)
                : query.OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.Id)
            : query.ApplySort(sort, SortMap, DefaultSort, row => row.Id);

        return ordered.Select(row => new HelpdeskRequestRow(
                row.Id,
                row.TicketKey,
                row.Type,
                row.Title,
                row.CreatedAtUtc,
                row.State,
                row.TicketStatus,
                row.RequesterName,
                row.RequesterUserId,
                row.NewsAtUtc != null,
                dbContext.Set<HelpdeskRequestFollower>().Any(follower => follower.RequestId == row.Id && follower.UserId == viewerUserId && follower.NewsAtUtc != null),
                row.Origin))
            .ToPagedResultAsync(request, cancellationToken);
    }

    // Without a reservation, when its attempt is due; with one, when it expired (the reservation counts it as an attempt).
    public async Task<IReadOnlyList<Guid>> ListDueIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
        await dbContext.Set<HelpdeskRequest>().AsNoTracking()
            .Where(request => request.State != HelpdeskRequestState.Received
                && (request.LeaseOwner == null ? request.NextAttemptAtUtc <= nowUtc : request.LeaseExpiresAtUtc <= nowUtc))
            .OrderBy(request => request.NextAttemptAtUtc).ThenBy(request => request.Id)
            .Select(request => request.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListDueReplyIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
        await (from reply in dbContext.Set<HelpdeskReply>().AsNoTracking()
            join request in dbContext.Set<HelpdeskRequest>() on reply.RequestId equals request.Id
            where reply.State != HelpdeskReplyState.Sent
                && (request.TicketStatus == null || request.TicketStatus != HelpdeskTicketStatus.Deleted)
                && (reply.LeaseOwner == null ? reply.NextAttemptAtUtc <= nowUtc : reply.LeaseExpiresAtUtc <= nowUtc)
            orderby reply.NextAttemptAtUtc, reply.Id
            select reply.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public async Task<DateTime?> FindNextDueAtAsync(TimeSpan classificationWait, CancellationToken cancellationToken)
    {
        var dueRequest = await dbContext.Set<HelpdeskRequest>().AsNoTracking()
            .Where(request => request.State != HelpdeskRequestState.Received
                && !(request.LeaseOwner == null
                    && request.TicketKey == null
                    && request.ClassificationState == HelpdeskClassificationState.Requested
                    && request.ClassificationRequestedAtUtc != null))
            .MinAsync(request => request.LeaseOwner == null ? request.NextAttemptAtUtc : request.LeaseExpiresAtUtc, cancellationToken);

        var oldestClassificationRequested = await dbContext.Set<HelpdeskRequest>().AsNoTracking()
            .Where(request => request.State != HelpdeskRequestState.Received
                && request.LeaseOwner == null
                && request.TicketKey == null
                && request.ClassificationState == HelpdeskClassificationState.Requested
                && request.ClassificationRequestedAtUtc != null)
            .MinAsync(request => (DateTime?)request.ClassificationRequestedAtUtc, cancellationToken);

        var dueClassification = oldestClassificationRequested?.Add(classificationWait);

        var dueReply = await (from reply in dbContext.Set<HelpdeskReply>().AsNoTracking()
            join request in dbContext.Set<HelpdeskRequest>() on reply.RequestId equals request.Id
            where reply.State != HelpdeskReplyState.Sent
                && (request.TicketStatus == null || request.TicketStatus != HelpdeskTicketStatus.Deleted)
            select reply.LeaseOwner == null ? (DateTime?)reply.NextAttemptAtUtc : reply.LeaseExpiresAtUtc)
            .MinAsync(cancellationToken);

        return Earliest(Earliest(dueRequest, dueClassification), dueReply);
    }

    private static DateTime? Earliest(DateTime? first, DateTime? second) =>
        first is null ? second : second is null || first <= second ? first : second;

    public async Task<bool> ExistsFailedAsync(CancellationToken cancellationToken) =>
        await dbContext.Set<HelpdeskRequest>().AsNoTracking()
            .AnyAsync(request => request.State == HelpdeskRequestState.Failed
                && (request.TicketStatus == null || request.TicketStatus != HelpdeskTicketStatus.Deleted), cancellationToken)
        || await (from reply in dbContext.Set<HelpdeskReply>().AsNoTracking()
            join request in dbContext.Set<HelpdeskRequest>() on reply.RequestId equals request.Id
            where reply.State == HelpdeskReplyState.Failed
                && (request.TicketStatus == null || request.TicketStatus != HelpdeskTicketStatus.Deleted)
            select reply.Id)
            .AnyAsync(cancellationToken);

    public async Task<IReadOnlyList<HelpdeskAttachmentFileRow>> ListAttachmentFilesAsync(Guid requestId, CancellationToken cancellationToken) =>
        await dbContext.Set<HelpdeskRequestAttachment>().AsNoTracking()
            .Where(attachment => attachment.RequestId == requestId)
            .OrderBy(attachment => attachment.Position)
            .Join(dbContext.Set<StoredFile>(), attachment => attachment.StoredFileId, file => file.Id,
                (attachment, file) => new HelpdeskAttachmentFileRow(attachment.Position, file.Id, file.StorageKey, file.ContentType))
            .ToListAsync(cancellationToken);

    public Task<HelpdeskVideoFileRow?> FindVideoFileAsync(Guid requestId, CancellationToken cancellationToken) =>
        (from request in dbContext.Set<HelpdeskRequest>().AsNoTracking()
         join file in dbContext.Set<StoredFile>() on request.VideoFileId equals file.Id
         where request.Id == requestId && request.VideoFileId != null
         select new HelpdeskVideoFileRow(file.Id, file.StorageKey, file.ContentType))
        .SingleOrDefaultAsync(cancellationToken);

    public async Task<HelpdeskRequestDetailRow?> FindDetailAsync(Guid requestId, Guid viewerUserId, CancellationToken cancellationToken)
    {
        var head = await dbContext.Set<HelpdeskRequest>().AsNoTracking()
            .Where(request => request.Id == requestId)
            .Select(request => new
            {
                request.Id,
                request.TicketKey,
                request.Type,
                request.Title,
                request.Description,
                request.CreatedAtUtc,
                request.State,
                request.TicketStatus,
                request.RequesterUserId,
                request.RequesterName,
                request.NewsAtUtc,
                request.VideoFileId,
                request.Origin,
                request.ClosedAtUtc,
                request.ConfirmedAtUtc,
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (head is null) return null;

        var follower = viewerUserId == Guid.Empty
            ? null
            : await dbContext.Set<HelpdeskRequestFollower>().AsNoTracking()
                .Where(item => item.RequestId == requestId && item.UserId == viewerUserId)
                .Select(item => new { item.NewsAtUtc })
                .SingleOrDefaultAsync(cancellationToken);
        var captures = await dbContext.Set<HelpdeskRequestAttachment>().AsNoTracking()
            .Where(attachment => attachment.RequestId == requestId)
            .OrderBy(attachment => attachment.Position)
            .Join(dbContext.Set<StoredFile>(), attachment => attachment.StoredFileId, file => file.Id,
                (attachment, file) => new HelpdeskCaptureRow(file.Id, file.ContentType))
            .ToListAsync(cancellationToken);
        var video = head.VideoFileId is { } videoFileId
            ? await dbContext.Set<StoredFile>().AsNoTracking()
                .Where(file => file.Id == videoFileId)
                .Select(file => new HelpdeskVideoDetailRow(file.Id, file.ContentType, file.Size))
                .SingleOrDefaultAsync(cancellationToken)
            : null;
        var comments = await dbContext.Set<HelpdeskSupportComment>().AsNoTracking()
            .Where(comment => comment.RequestId == requestId)
            .Select(comment => new HelpdeskSupportCommentRow(comment.Id, comment.Text, comment.WrittenAtUtc))
            .ToListAsync(cancellationToken);
        var replies = await dbContext.Set<HelpdeskReply>().AsNoTracking()
            .Where(reply => reply.RequestId == requestId)
            .Select(reply => new HelpdeskReplyRow(reply.Id, reply.Text, reply.CreatedAtUtc, reply.State, reply.Kind, reply.AuthorUserId, reply.AuthorName))
            .ToListAsync(cancellationToken);
        return new HelpdeskRequestDetailRow(
            head.Id,
            head.TicketKey,
            head.Type,
            head.Title,
            head.Description,
            head.CreatedAtUtc,
            head.State,
            head.TicketStatus,
            head.RequesterUserId,
            head.RequesterName,
            head.NewsAtUtc,
            captures,
            comments,
            replies,
            video,
            head.Origin,
            IsFollowing: follower is not null,
            FollowerNewsAtUtc: follower?.NewsAtUtc,
            ClosedAtUtc: head.ClosedAtUtc,
            ConfirmedAtUtc: head.ConfirmedAtUtc);
    }

    public async Task<HelpdeskCaptureFileRow?> FindCaptureAsync(Guid requestId, Guid fileId, Guid viewerUserId, CancellationToken cancellationToken)
    {
        var capture = await (from attachment in dbContext.Set<HelpdeskRequestAttachment>().AsNoTracking()
            join request in dbContext.Set<HelpdeskRequest>() on attachment.RequestId equals request.Id
            join file in dbContext.Set<StoredFile>() on attachment.StoredFileId equals file.Id
            where attachment.RequestId == requestId && attachment.StoredFileId == fileId
            select new HelpdeskCaptureFileRow(
                request.RequesterUserId,
                file.StorageKey,
                file.ContentType,
                request.State,
                request.TicketKey,
                request.TicketStatus,
                dbContext.Set<HelpdeskRequestFollower>().Any(follower => follower.RequestId == request.Id && follower.UserId == viewerUserId)))
            .SingleOrDefaultAsync(cancellationToken);
        if (capture is not null) return capture;

        return await (from request in dbContext.Set<HelpdeskRequest>().AsNoTracking()
            join file in dbContext.Set<StoredFile>() on request.VideoFileId equals file.Id
            where request.Id == requestId && request.VideoFileId == fileId
            select new HelpdeskCaptureFileRow(
                request.RequesterUserId,
                file.StorageKey,
                file.ContentType,
                request.State,
                request.TicketKey,
                request.TicketStatus,
                dbContext.Set<HelpdeskRequestFollower>().Any(follower => follower.RequestId == request.Id && follower.UserId == viewerUserId),
                true))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public Task<HelpdeskRequestSyncTargetRow?> FindSyncTargetAsync(Guid requestId, Guid viewerUserId, CancellationToken cancellationToken) =>
        dbContext.Set<HelpdeskRequest>().AsNoTracking()
            .Where(request => request.Id == requestId)
            .Select(request => new HelpdeskRequestSyncTargetRow(
                request.RequesterUserId,
                request.TicketKey,
                request.State,
                request.TicketStatus,
                dbContext.Set<HelpdeskRequestFollower>().Any(follower => follower.RequestId == request.Id && follower.UserId == viewerUserId),
                request.ClosedAtUtc, request.TicketCheckedAtUtc))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<HelpdeskProposalRequestRow?> FindByProposalIdAsync(Guid proposalId, CancellationToken cancellationToken) =>
        dbContext.Set<HelpdeskRequest>().AsNoTracking()
            .Where(request => request.ProposalId == proposalId)
            .Select(request => new HelpdeskProposalRequestRow(request.Id, request.RequesterUserId, request.TicketKey))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<DateTime>> ListRecentCreationTimesAsync(
        Guid requesterUserId,
        DateTime sinceExclusiveUtc,
        int limit,
        CancellationToken cancellationToken) =>
        await dbContext.Set<HelpdeskRequest>().AsNoTracking()
            .Where(request => request.RequesterUserId == requesterUserId && request.CreatedAtUtc > sinceExclusiveUtc)
            .OrderByDescending(request => request.CreatedAtUtc)
            .Select(request => request.CreatedAtUtc)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<HelpdeskSimilarRequestRow>> ListSimilarAsync(
        IReadOnlyList<string> terms,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(terms);
        if (terms.Count == 0 || limit <= 0) return [];
        if (terms.Any(term => string.IsNullOrEmpty(term) || !term.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c))))
        {
            throw new ArgumentException("Search terms must contain only lowercase ASCII letters and digits.", nameof(terms));
        }

        var tsQuery = string.Join(" | ", terms.Select(term => term + ":*"));
        return await dbContext.Set<HelpdeskRequest>().AsNoTracking()
            // A system request (phase 6) only opens from «De todos»: it is never offered to whoever writes a new request.
            .Where(request => request.State == HelpdeskRequestState.Received
                && request.Origin != HelpdeskRequestOrigin.System
                && request.TicketKey != null
                && (request.TicketStatus == null
                    || request.TicketStatus == HelpdeskTicketStatus.ToDo
                    || request.TicketStatus == HelpdeskTicketStatus.InProgress)
                && EF.Functions.ToTsVector("simple", request.SearchText).Matches(EF.Functions.ToTsQuery("simple", tsQuery)))
            .OrderByDescending(request => EF.Functions.ToTsVector("simple", request.SearchText).Rank(EF.Functions.ToTsQuery("simple", tsQuery)))
            .ThenByDescending(request => request.CreatedAtUtc)
            .ThenBy(request => request.Id)
            .Take(limit)
            .Select(request => new HelpdeskSimilarRequestRow(request.Id, request.TicketKey!, request.Title, request.State, request.TicketStatus))
            .ToListAsync(cancellationToken);
    }
}
