using System.Globalization;
using System.Linq.Expressions;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal sealed class FormOverviewReader(ApplicationDbContext db) : IFormOverviewReader
{
    public async Task<FormOverviewResponse> FindPageAsync(Guid actorUserId, ListFormOverviewRequest request, string culture,
        bool canReadRecords, bool canDecide, bool canCreate, CancellationToken cancellationToken)
    {
        var query = Query(actorUserId, request, culture, canReadRecords, canDecide, canCreate);
        var counts = await query.GroupBy(_ => 1).Select(group => new FormOverviewCounts(
            group.Count(row => row.DeactivatedAtUtc == null),
            group.Count(row => row.DeactivatedAtUtc != null),
            canDecide ? group.Count(row => row.DeactivatedAtUtc != null && row.PendingApprovalCount > 0) : null))
            .SingleOrDefaultAsync(cancellationToken) ?? new(0, 0, canDecide ? 0 : null);
        if (!(canReadRecords && canDecide && request.PendingOnly))
            query = request.State == "Deactivated"
                ? query.Where(row => row.DeactivatedAtUtc != null)
                : query.Where(row => row.DeactivatedAtUtc == null);
        var page = await query.ToPagedResultAsync(request, cancellationToken);
        return new(new(page.Items.Select(row => new FormOverviewFormResponse(row.Id, row.Name, row.Prefix,
            row.DeactivatedAtUtc, row.PendingApprovalCount, row.ResponseCount,
            row.LastRecordId is { } id ? new(id, row.Prefix + "-" + row.LastNumber!.Value.ToString("D6", CultureInfo.InvariantCulture),
                row.LastSubmittedAtUtc!.Value, row.LastState!.Value.ToString()) : null)).ToArray(), page.Page, page.PageSize, page.TotalCount), counts);
    }

    private IQueryable<OverviewRow> Query(Guid actorUserId, ListFormOverviewRequest request, string culture,
        bool canReadRecords, bool canDecide, bool canCreate)
    {
        var nameColumn = culture == "en" ? "DisplayNameEn" : "DisplayNameEs";
        // Whoever only loads counts their own responses and sees their last one (CW6-C).
        var own = !canReadRecords && canCreate;
        // Only current responses that were not voided count. A correction keeps its number, so the count is no longer
        // LastRecordNumber; the last one is the current version with the highest number.
        // EC-3: counted has no ORDER BY (so LongCount uses the covering index IX_BusinessFormRecords_Current_DefinitionId_Number
        // with INCLUDE ("State") directly), and the four last-response columns come from a single lateral join (1 probe instead of 6).
        var counted = db.Set<BusinessFormRecord>().AsNoTracking()
            .Where(record => record.ReplacedByRecordId == null && record.State != FormRecordState.Voided);
        var visible = canReadRecords ? counted : counted.Where(record => record.ActorUserId == actorUserId);
        var awaiting = FormPendingDecisionQuery.AwaitingDecisionOf(db, actorUserId);
        var published = from definition in Definitions()
                        join version in db.Set<BusinessFormVersion>().AsNoTracking().Where(version => version.PublishedCultures != null)
                            on definition.ActiveVersionId equals version.Id
                        select new
                        {
                            definition.Id,
                            Name = version.PublishedCultures!.Contains(culture) ? EF.Property<string>(version, nameColumn)
                                : version.Culture == "en" ? EF.Property<string>(version, "DisplayNameEn") : EF.Property<string>(version, "DisplayNameEs"),
                            definition.Prefix,
                            definition.DeactivatedAtUtc,
                        };
        var query = canReadRecords || own
            ? from form in published
              from last in visible.Where(record => record.DefinitionId == form.Id)
                  .OrderByDescending(record => record.Number)
                  .Select(record => new { Id = (Guid?)record.Id, Number = (long?)record.Number, SubmittedAtUtc = (DateTime?)record.SubmittedAtUtc, State = (FormRecordState?)record.State })
                  .Take(1)
                  .DefaultIfEmpty()
              select new OverviewRow
              {
                  Id = form.Id,
                  Name = form.Name,
                  Prefix = form.Prefix,
                  DeactivatedAtUtc = form.DeactivatedAtUtc,
                  PendingApprovalCount = canDecide ? awaiting.Count(task => task.DefinitionId == form.Id) : null,
                  ResponseCount = visible.LongCount(record => record.DefinitionId == form.Id),
                  LastRecordId = last.Id,
                  LastNumber = last.Number,
                  LastSubmittedAtUtc = last.SubmittedAtUtc,
                  LastState = last.State,
              }
            : from form in published
              select new OverviewRow
              {
                  Id = form.Id,
                  Name = form.Name,
                  Prefix = form.Prefix,
                  DeactivatedAtUtc = form.DeactivatedAtUtc,
                  PendingApprovalCount = canDecide ? awaiting.Count(task => task.DefinitionId == form.Id) : null,
                  ResponseCount = null,
                  LastRecordId = null,
                  LastNumber = null,
                  LastSubmittedAtUtc = null,
                  LastState = null,
              };
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var pattern = LikePatterns.Contains(request.Search.Trim());
            query = query.Where(row => EF.Functions.ILike(row.Name, pattern, LikePatterns.EscapeCharacter)
                || EF.Functions.ILike(row.Prefix, pattern, LikePatterns.EscapeCharacter));
        }
        if (!canReadRecords && !canCreate || request.PendingOnly) query = query.Where(row => row.PendingApprovalCount > 0);
        // Every column sorts (OT1-C); the usual order also breaks ties: what awaits approval first, then the last response
        // received (a form without one goes last) and the name.
        return query.ApplySortWithDefaultOrder(SortDescriptor.Parse(request.Sort), SortableFields, UsualOrder, row => row.Id);
    }

    private static readonly Dictionary<string, Expression<Func<OverviewRow, object?>>> SortableFields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["name"] = row => row.Name,
        // Active before deactivated, the order of the segment.
        ["formState"] = row => row.DeactivatedAtUtc != null,
        ["pendingApprovalCount"] = row => row.PendingApprovalCount,
        ["responseCount"] = row => row.ResponseCount,
        // The number reads as prefix and counter, so it sorts by both; a form without responses has neither, so the forms without
        // responses tie and keep the usual order.
        ["lastResponseNumber"] = row => new { Prefix = row.LastNumber == null ? null : row.Prefix, row.LastNumber },
        ["lastSubmittedAtUtc"] = row => row.LastSubmittedAtUtc,
        ["lastResponseState"] = row => row.LastState,
    };

    private static readonly SortKey<OverviewRow>[] UsualOrder =
        [new(row => row.PendingApprovalCount > 0, true), new(row => row.LastSubmittedAtUtc, true), new(row => row.Name, false)];

    private IQueryable<BusinessFormDefinition> Definitions() => FormOverviewDefinitionQuery.Published(db);

    private sealed class OverviewRow
    {
        public Guid Id { get; init; }
        public string Name { get; init; } = "";
        public string Prefix { get; init; } = "";
        public DateTime? DeactivatedAtUtc { get; init; }
        public int? PendingApprovalCount { get; init; }
        public long? ResponseCount { get; init; }
        public Guid? LastRecordId { get; init; }
        public long? LastNumber { get; init; }
        public DateTime? LastSubmittedAtUtc { get; init; }
        public FormRecordState? LastState { get; init; }
    }
}