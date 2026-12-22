using System.Linq.Expressions;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal sealed class FormMissingRequestReader(ApplicationDbContext dbContext) : IFormMissingRequestReader
{
    private sealed class TopicAggregate
    {
        public Guid Id { get; init; }
        public long Revision { get; init; }
        public string Name { get; init; } = "";
        public string Description { get; init; } = "";
        public string OriginalCulture { get; init; } = "";
        public int RequestCount { get; init; }
        public int PersonCount { get; init; }
        public DateTime LastRequestedAtUtc { get; init; }
        public BusinessFormMissingTopicState State { get; init; }
        public Guid? DiscardedByUserId { get; init; }
        public string? DiscardedByName { get; init; }
        public DateTime? DiscardedAtUtc { get; init; }
        public Guid? ReviewedByUserId { get; init; }
        public string? ReviewedByName { get; init; }
        public DateTime? ReviewedAtUtc { get; init; }
    }
    public async Task<IReadOnlyList<FormMissingTopicRow>> ListAssistantTopicsAsync(CancellationToken ct) =>
        await dbContext.Set<BusinessFormMissingTopic>().AsNoTracking().Where(topic => topic.State == BusinessFormMissingTopicState.Pending && topic.ReviewedAtUtc != null).OrderBy(topic => topic.Id).Take(101)
            .Select(topic => new FormMissingTopicRow(topic.Id,topic.Name,topic.Description,topic.OriginalCulture)).ToArrayAsync(ct);

    // O55: the most app-only forms a request for a missing form is compared with; ordered by id, so the cut is stable.
    public const int AppOnlyLimit = 200;
    public async Task<IReadOnlyList<FormAppOnlyRow>> ListAppOnlyFormsAsync(CancellationToken ct) =>
        await FormOfferableVersionQuery.Versions(dbContext).Where(version => version.AppOnly)
            .OrderBy(version => version.DefinitionId).Take(AppOnlyLimit)
            .Select(version => new FormAppOnlyRow(version.DefinitionId,version.NameJson!,version.Culture!,
                dbContext.Set<BusinessFormDefinition>().Where(definition => definition.Id == version.DefinitionId).Select(definition => definition.Icon).Single())).ToArrayAsync(ct);

    public async Task<MissingFormTopicsPageResponse> FindPageAsync(ListMissingFormTopicsRequest request,CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(request.Page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.PageSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(request.Page, int.MaxValue / request.PageSize);

        var matchingTopics = dbContext.Set<BusinessFormMissingTopic>().AsNoTracking()
            .Where(topic => dbContext.Set<BusinessFormMissingRequest>().Any(missing => missing.TopicId == topic.Id));
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var pattern = LikePatterns.Contains(request.Search.Trim());
            matchingTopics = matchingTopics.Where(topic => EF.Functions.ILike(topic.Name,pattern,LikePatterns.EscapeCharacter)
                || EF.Functions.ILike(topic.Description,pattern,LikePatterns.EscapeCharacter));
        }

        // EC-3: compute Pending/Discarded topic counts, filtered totalCount and totalRequests in one summary pass without
        // evaluating COUNT(DISTINCT SubjectUserId) four separate times.
        var summary = await matchingTopics
            .GroupBy(topic => topic.State)
            .Select(group => new
            {
                State = group.Key,
                Topics = group.Count(),
                Requests = group.Sum(topic => dbContext.Set<BusinessFormMissingRequest>().Count(missing => missing.TopicId == topic.Id)),
            })
            .ToArrayAsync(ct);

        var pending = summary.SingleOrDefault(group => group.State == BusinessFormMissingTopicState.Pending);
        var discarded = summary.SingleOrDefault(group => group.State == BusinessFormMissingTopicState.Discarded);
        var counts = new MissingFormTopicStateCounts(pending?.Topics ?? 0, discarded?.Topics ?? 0);

        BusinessFormMissingTopicState? parsedState = request.State is { } state
            ? Enum.Parse<BusinessFormMissingTopicState>(state)
            : null;

        var totalCount = parsedState switch
        {
            BusinessFormMissingTopicState.Pending => counts.Pending,
            BusinessFormMissingTopicState.Discarded => counts.Discarded,
            _ => counts.Pending + counts.Discarded,
        };
        var totalRequests = parsedState switch
        {
            BusinessFormMissingTopicState.Pending => pending?.Requests ?? 0,
            BusinessFormMissingTopicState.Discarded => discarded?.Requests ?? 0,
            _ => (pending?.Requests ?? 0) + (discarded?.Requests ?? 0),
        };

        if (totalCount == 0)
        {
            return new([], request.Page, request.PageSize, 0, 0, counts);
        }

        var query = Aggregates();
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var pattern = LikePatterns.Contains(request.Search.Trim());
            query = query.Where(topic => EF.Functions.ILike(topic.Name,pattern,LikePatterns.EscapeCharacter)
                || EF.Functions.ILike(topic.Description,pattern,LikePatterns.EscapeCharacter));
        }
        if (parsedState is { } filteredState)
        {
            query = query.Where(topic => topic.State == filteredState);
        }

        var items = await Sorted(query,request)
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            .ToListAsync(ct);
        return new(items,request.Page,request.PageSize,totalCount,totalRequests,counts);
    }
    // Every column with a datum (OT1-C), by the id of its column in the front: who discarded a topic by the name of their account (one without
    // it shows «—» and goes last) and the counts of the row.
    private static readonly Dictionary<string,Expression<Func<TopicAggregate,object?>>> SortableFields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["name"] = topic => topic.Name,
        ["discardedBy"] = topic => topic.DiscardedByName,
        ["discardedAtUtc"] = topic => topic.DiscardedAtUtc,
        ["requestCount"] = topic => topic.RequestCount,
        ["personCount"] = topic => topic.PersonCount,
        ["lastRequestedAtUtc"] = topic => topic.LastRequestedAtUtc,
    };
    // The topics in the asked order, the last request first without one and to break ties, without running them.
    private static IQueryable<MissingFormTopicResponse> Sorted(IQueryable<TopicAggregate> query,ListMissingFormTopicsRequest request) =>
        Project(query.ApplySort(SortDescriptor.Parse(request.Sort),SortableFields,new("lastRequestedAtUtc",true),topic => topic.Id));
    public Task<MissingFormTopicResponse?> FindAsync(Guid topicId,CancellationToken ct) => Project(Aggregates().Where(topic => topic.Id == topicId)).SingleOrDefaultAsync(ct);

    private IQueryable<TopicAggregate> Aggregates()
    {
        var requests = dbContext.Set<BusinessFormMissingRequest>().AsNoTracking().GroupBy(request => request.TopicId)
            .Select(group => new { TopicId = group.Key,RequestCount = group.Count(),PersonCount = group.Select(request => request.SubjectUserId).Distinct().Count(),
                LastRequestedAtUtc = group.Max(request => request.RequestedAtUtc) });
        return from topic in dbContext.Set<BusinessFormMissingTopic>().AsNoTracking()
               join aggregate in requests on topic.Id equals aggregate.TopicId
               join reviewer in dbContext.Users.AsNoTracking() on topic.ReviewedByUserId equals reviewer.Id into reviewers
               from reviewer in reviewers.DefaultIfEmpty()
               join discarder in dbContext.Users.AsNoTracking() on topic.DiscardedByUserId equals discarder.Id into discarders
               from discarder in discarders.DefaultIfEmpty()
               select new TopicAggregate { Id = topic.Id,Revision = topic.Revision,Name = topic.Name,Description = topic.Description,OriginalCulture = topic.OriginalCulture,
                   RequestCount = aggregate.RequestCount,PersonCount = aggregate.PersonCount,LastRequestedAtUtc = aggregate.LastRequestedAtUtc,State = topic.State,
                   DiscardedByUserId = topic.DiscardedByUserId,DiscardedAtUtc = topic.DiscardedAtUtc,ReviewedByUserId = topic.ReviewedByUserId,ReviewedAtUtc = topic.ReviewedAtUtc,
                   ReviewedByName = reviewer.DisplayName,
                   DiscardedByName = discarder.DisplayName };
    }
    private static IQueryable<MissingFormTopicResponse> Project(IQueryable<TopicAggregate> query) => query.Select(topic => new MissingFormTopicResponse(
        topic.Id,topic.Revision,topic.Name,topic.Description,topic.OriginalCulture,topic.RequestCount,topic.PersonCount,topic.LastRequestedAtUtc,topic.State.ToString(),
        topic.DiscardedByUserId.HasValue ? new FormAuthorResponse(topic.DiscardedByUserId.Value,topic.DiscardedByName) : null,topic.DiscardedAtUtc,
        topic.ReviewedByUserId.HasValue ? new FormAuthorResponse(topic.ReviewedByUserId.Value,topic.ReviewedByName) : null,topic.ReviewedAtUtc));
}
