using System.Linq.Expressions;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using ArquitecturaBase.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

// The summary of a catalog's detail (FormCatalogReader.DetailSummary) is cached in Redis outside transactions (AB-359).
internal sealed partial class FormCatalogReader(
    ApplicationDbContext dbContext,
    RedisCache? cache = null,
    IOptions<LoginCodeHashOptions>? hashing = null,
    ILogger<FormCatalogReader>? logger = null) : IFormCatalogReader
{
    private sealed class CatalogWithUsage
    {
        public BusinessFormCatalog Catalog { get; init; } = null!;
        public int UsageCount { get; init; }
    }

    private IQueryable<Guid> ActiveDefinitions(Guid catalogId) =>
        dbContext.Set<BusinessFormCatalogReference>().AsNoTracking()
            .Where(reference => reference.CatalogId == catalogId && reference.CountsAsActiveUsage)
            .Select(reference => reference.SubTargetId ?? reference.TargetId).Distinct();

    public async Task<FormCatalogsPageResponse> FindPageAsync(ListFormCatalogsRequest request, bool canEdit, bool canReadForms,
        CancellationToken cancellationToken, bool canReadRecords = false, bool canReadPersonAttributes = false)
    {
        var nameColumn = request.DisplayCulture == "en" ? "DisplayNameEn" : "DisplayNameEs";
        var descriptionColumn = request.DisplayCulture == "en" ? "DisplayDescriptionEn" : "DisplayDescriptionEs";
        var originGroups = await FilterCatalogs(request with { Kind = null }, nameColumn, descriptionColumn)
            .GroupBy(value => value.Kind)
            .Select(group => new { Kind = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);
        var originCounts = new FormCatalogOriginCounts(originGroups.Sum(group => group.Count),
            originGroups.SingleOrDefault(group => group.Kind == BusinessFormCatalogKind.Manual)?.Count ?? 0,
            originGroups.SingleOrDefault(group => group.Kind == BusinessFormCatalogKind.Filters)?.Count ?? 0)
        { External = originGroups.SingleOrDefault(group => group.Kind == BusinessFormCatalogKind.External)?.Count ?? 0 };
        var page = await ListQuery(request, canEdit, canReadForms).ToPagedResultAsync(request, cancellationToken);

        return new FormCatalogsPageResponse(page.Items, page.Page, page.PageSize, page.TotalCount,
            new FormCatalogFilterCounts(originCounts));
    }

    // The filters, the order and the projection of the list, without running them.
    private IQueryable<FormCatalogListItemResponse> ListQuery(ListFormCatalogsRequest request, bool canEdit, bool canReadForms)
    {
        var nameColumn = request.DisplayCulture == "en" ? "DisplayNameEn" : "DisplayNameEs";
        var descriptionColumn = request.DisplayCulture == "en" ? "DisplayDescriptionEn" : "DisplayDescriptionEs";
        var catalogs = FilterCatalogs(request, nameColumn, descriptionColumn);
        var query = catalogs.Select(catalog => new CatalogWithUsage
        {
            Catalog = catalog,
            UsageCount = canReadForms ? dbContext.Set<BusinessFormCatalogReference>()
                .Where(reference => reference.CatalogId == catalog.Id && reference.CountsAsActiveUsage)
                .Select(reference => reference.SubTargetId ?? reference.TargetId).Distinct().Count() : 0,
        });
        // Every column with a datum sorts by what the row shows, with the id of its column in the front (OT1-C).
        var sortable = new Dictionary<string, Expression<Func<CatalogWithUsage, object?>>>(StringComparer.OrdinalIgnoreCase)
        {
            ["name"] = value => EF.Property<string>(value.Catalog, nameColumn),
            // «De dónde salen», in the order its kinds were declared: written by hand, from the base and from another system.
            ["kind"] = value => value.Catalog.Kind,
            ["revision"] = value => value.Catalog.Revision,
            // The active options, as the row counts them: a catalog of people shows none («—») and goes last in both directions.
            ["optionsCount"] = value => value.Catalog.Kind == BusinessFormCatalogKind.Manual || value.Catalog.Kind == BusinessFormCatalogKind.External
                ? dbContext.Set<BusinessFormCatalogItem>().Count(item => item.CatalogId == value.Catalog.Id && item.IsActive) : (int?)null,
            ["usageCount"] = value => value.UsageCount,
            // «Estado»: the active catalogs first, as its filter offers them.
            ["state"] = value => !value.Catalog.IsActive,
        };
        return query.ApplySort(SortDescriptor.Parse(request.Sort), sortable, new("name", false), value => value.Catalog.Id)
            .Select(value => new FormCatalogListItemResponse(value.Catalog.Id, EF.Property<string>(value.Catalog, nameColumn),
                EF.Property<string>(value.Catalog, descriptionColumn) == "" ? null : EF.Property<string>(value.Catalog, descriptionColumn),
                value.Catalog.Kind.ToString(), value.Catalog.Kind == BusinessFormCatalogKind.Manual || value.Catalog.Kind == BusinessFormCatalogKind.External
                    ? dbContext.Set<BusinessFormCatalogItem>().Count(item => item.CatalogId == value.Catalog.Id && item.IsActive) : (int?)null,
                canReadForms ? value.UsageCount : null, value.Catalog.IsActive ? "Active" : "Inactive", null, canEdit, value.Catalog.ValueType.ToString())
            {
                Icon = value.Catalog.Icon,
                Deletion = value.Catalog.Kind == BusinessFormCatalogKind.External
                    || value.Catalog.ProposalState == BusinessFormCatalogProposalState.Pending
                    || value.Catalog.ProposalState == BusinessFormCatalogProposalState.Discarded
                        ? null
                        : new FormCatalogDeletionResponse(true, value.Catalog.Revision,
                            value.Catalog.Kind == BusinessFormCatalogKind.Manual
                                ? dbContext.Set<BusinessFormCatalogItem>().Count(item => item.CatalogId == value.Catalog.Id)
                                : null,
                            Array.Empty<FormCatalogDeletionUseResponse>()),
            });
    }

    private IQueryable<BusinessFormCatalog> FilterCatalogs(ListFormCatalogsRequest request, string nameColumn, string descriptionColumn)
    {
        // CP1-A: the folder also bounds the counts by origin, which reuse this filter.
        var query = dbContext.Set<BusinessFormCatalog>().AsNoTracking().InFolder(dbContext, request.FolderId, request.WithoutFolder);
        if (request.Kind is not null) query = query.Where(value => value.Kind.ToString() == request.Kind);
        query = request.State switch
        {
            "Active" => query.Where(value => value.IsActive),
            "Inactive" => query.Where(value => !value.IsActive),
            "Unavailable" => query.Where(_ => false),
            _ => query,
        };
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var pattern = LikePatterns.Contains(request.Search.Trim());
            query = query.Where(value => EF.Functions.ILike(EF.Property<string>(value, nameColumn), pattern, LikePatterns.EscapeCharacter)
                || EF.Functions.ILike(EF.Property<string>(value, descriptionColumn), pattern, LikePatterns.EscapeCharacter)
                || EF.Functions.ILike(value.Key, pattern, LikePatterns.EscapeCharacter));
        }
        return query;
    }

    public async Task<IReadOnlyList<FormCatalogStoredItemRow>> ListAllItemsAsync(Guid catalogId, CancellationToken cancellationToken) =>
        await dbContext.Set<BusinessFormCatalogItem>().AsNoTracking().Where(item => item.CatalogId == catalogId)
            .OrderBy(item => item.Position).ThenBy(item => item.Id)
            .Select(item => new FormCatalogStoredItemRow(item.Id, item.CatalogId, item.Code, item.TextEs, item.TextEn,
                item.DetailEs, item.DetailEn, item.Position, item.IsActive, item.Value, item.FieldValuesJson)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<FormCatalogStoredItemRow>> ListItemsByIdsAsync(IReadOnlyCollection<Guid> itemIds,
        IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken)
    {
        if (itemIds.Count == 0 || catalogIds.Count == 0) return [];
        return await dbContext.Set<BusinessFormCatalogItem>().AsNoTracking()
            .Where(item => itemIds.Contains(item.Id) && catalogIds.Contains(item.CatalogId))
            .Select(item => new FormCatalogStoredItemRow(item.Id, item.CatalogId, item.Code, item.TextEs, item.TextEn,
                item.DetailEs, item.DetailEn, item.Position, item.IsActive, item.Value, item.FieldValuesJson))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<FormCatalogItemLabelRow>> ListItemLabelsAsync(IReadOnlyCollection<Guid> itemIds,
        IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken)
    {
        if (itemIds.Count == 0 || catalogIds.Count == 0) return [];

        // Each source returns its selected labels as a group. The receiving page only needs both texts and their identity.
        var sources = await dbContext.Database.SqlQueryRaw<CatalogItemLabelGroupRow>("""
            SELECT "CatalogId", jsonb_agg(jsonb_build_object('id', "Id", 'textEs', "TextEs", 'textEn', "TextEn"))::text AS "Labels"
            FROM "BusinessFormCatalogItems"
            WHERE "Id" = ANY({0}) AND "CatalogId" = ANY({1})
            GROUP BY "CatalogId"
            """, itemIds.ToArray(), catalogIds.ToArray()).ToListAsync(cancellationToken);
        return sources.SelectMany(source => JsonSerializer.Deserialize<CatalogItemLabelTextRow[]>(source.Labels, JsonSerializerOptions.Web)!
            .Select(label => new FormCatalogItemLabelRow(label.Id, source.CatalogId, label.TextEs, label.TextEn))).ToArray();
    }

    private sealed record CatalogItemLabelGroupRow(Guid CatalogId, string Labels);
    private sealed record CatalogItemLabelTextRow(Guid Id, string? TextEs, string? TextEn);

    public Task<bool> ExistsActiveItemAsync(Guid catalogId, Guid itemId, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormCatalogItem>().AsNoTracking().AnyAsync(item =>
            item.Id == itemId && item.CatalogId == catalogId && item.IsActive, cancellationToken);

    public async Task<IReadOnlyList<FormCatalogStoredItemRow>> ListOfferItemsAsync(Guid catalogId, CancellationToken cancellationToken,
        string? fieldValueContainmentJson = null, int limit = 201) =>
        await FindOfferItems(catalogId, fieldValueContainmentJson, limit)
            .Select(item => new FormCatalogStoredItemRow(item.Id, item.CatalogId, item.Code, item.TextEs, item.TextEn,
                item.DetailEs, item.DetailEn, item.Position, item.IsActive, item.Value, item.FieldValuesJson)).ToListAsync(cancellationToken);

    private IQueryable<BusinessFormCatalogItem> FindOfferItems(Guid catalogId, string? fieldValueContainmentJson, int limit)
    {
        var items = dbContext.Set<BusinessFormCatalogItem>().AsNoTracking().Where(item => item.CatalogId == catalogId && item.IsActive);
        if (fieldValueContainmentJson is not null)
            items = items.Where(item => EF.Functions.JsonContains(item.FieldValuesJson, fieldValueContainmentJson));
        return items.OrderBy(item => item.Position).ThenBy(item => item.Id).Take(limit);
    }

    public Task<FormCatalogStoredRow?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormCatalog>().AsNoTracking().Where(value => value.Id == id)
            .Select(value => new FormCatalogStoredRow(value.Id, value.Key, value.NameJson, value.DescriptionJson, value.OriginalCulture, value.Kind.ToString(),
                value.Revision, value.IsActive, value.CreatedAtUtc, value.CreatedBy, value.ModifiedAtUtc, value.ModifiedBy,
                dbContext.Set<BusinessFormCatalogItem>().Count(item => item.CatalogId == value.Id), value.FiltersJson, value.ProposalEvidenceJson, value.ProposalState, value.ProposalDecidedByUserId, value.ProposalDecidedAtUtc, value.ValueType.ToString(), value.LastImportSha256, value.LastImportAtUtc, value.FieldsJson, value.PresentationJson, value.ProposalId)
                {
                    UsageCount = dbContext.Set<BusinessFormCatalogReference>()
                        .Where(reference => reference.CatalogId == value.Id && reference.CountsAsActiveUsage)
                        .Select(reference => reference.SubTargetId ?? reference.TargetId).Distinct().Count(),
                    FeedRefreshedAtUtc = value.FeedRefreshedAtUtc, FeedFailedAtUtc = value.FeedFailedAtUtc, FeedFailureCode = value.FeedFailureCode, Icon = value.Icon })
            .SingleOrDefaultAsync(cancellationToken);

    // AB-358: only the catalog's own row, so validating a source does not grow with its options.
    public Task<FormCatalogSourceRow?> FindSourceAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormCatalog>().AsNoTracking().Where(catalog => catalog.Id == id)
            .Select(catalog => new FormCatalogSourceRow(catalog.Id, catalog.NameJson, catalog.Kind.ToString(), catalog.Revision,
                catalog.IsActive, catalog.FiltersJson, catalog.ValueType.ToString(), catalog.FieldsJson, catalog.PresentationJson))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<int> CountActiveItemsAsync(Guid catalogId, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormCatalogItem>().AsNoTracking()
            .CountAsync(item => item.CatalogId == catalogId && item.IsActive, cancellationToken);

    public Task<long?> FindItemsRevisionAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormCatalog>().AsNoTracking().Where(catalog => catalog.Id == id)
            .Select(catalog => (long?)catalog.Revision).SingleOrDefaultAsync(cancellationToken);

    public Task<int> CountUsageAsync(Guid catalogId, CancellationToken cancellationToken) =>
        ActiveDefinitions(catalogId).CountAsync(cancellationToken);

    public async Task<PagedResult<FormCatalogItemResponse>> ListItemsAsync(Guid id, ListFormCatalogItemsRequest request, CancellationToken cancellationToken)
    {
        var sortable = new Dictionary<string, Expression<Func<BusinessFormCatalogItem, object?>>>(StringComparer.OrdinalIgnoreCase)
        {
            ["position"] = value => value.Position,
            ["code"] = value => value.Code,
            // The text in the UI culture or, without a translation, the other one (the catalog's original).
            ["text"] = value => request.DisplayCulture == "en"
                ? value.TextEn == null || value.TextEn.Trim() == "" ? value.TextEs : value.TextEn
                : value.TextEs == null || value.TextEs.Trim() == "" ? value.TextEn : value.TextEs,
            ["isActive"] = value => value.IsActive,
        };
        var rows = await FilterItems(id, request).ApplySort(SortDescriptor.Parse(request.Sort), sortable, new("position", false), value => value.Id)
            .Select(value => new FormCatalogStoredItemRow(value.Id, value.CatalogId, value.Code, value.TextEs, value.TextEn,
                value.DetailEs, value.DetailEn, value.Position, value.IsActive, value.Value, value.FieldValuesJson)).ToPagedResultAsync(request, cancellationToken);
        var items = await PresentItemsAsync(id, rows.Items, cancellationToken);
        return new(items, rows.Page, rows.PageSize, rows.TotalCount);
    }

    public Task<PagedResult<FormRuleConditionChoiceResponse>> ListConditionChoicesAsync(Guid catalogId, ListFormCatalogItemsRequest request,
        CancellationToken cancellationToken) => FilterItems(catalogId, request).OrderBy(value => value.Position).ThenBy(value => value.Id)
        .Select(value => new FormRuleConditionChoiceResponse(value.Id, (request.DisplayCulture == "en"
            ? value.TextEn == null || value.TextEn.Trim() == "" ? value.TextEs : value.TextEn
            : value.TextEs == null || value.TextEs.Trim() == "" ? value.TextEn : value.TextEs) ?? ""))
        .ToPagedResultAsync(request, cancellationToken);

    private IQueryable<BusinessFormCatalogItem> FilterItems(Guid catalogId, ListFormCatalogItemsRequest request)
    {
        var query = dbContext.Set<BusinessFormCatalogItem>().AsNoTracking().Where(value => value.CatalogId == catalogId);
        if (request.IsActive.HasValue) query = query.Where(value => value.IsActive == request.IsActive.Value);
        if (request.Ids.Count > 0) query = query.Where(value => request.Ids.Contains(value.Id));
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var pattern = LikePatterns.Contains(request.Search.Trim());
            query = query.Where(value => EF.Functions.ILike(value.Code, pattern, LikePatterns.EscapeCharacter)
                || EF.Functions.ILike(request.DisplayCulture == "en"
                    ? value.TextEn == null || value.TextEn.Trim() == "" ? value.TextEs! : value.TextEn
                    : value.TextEs == null || value.TextEs.Trim() == "" ? value.TextEn! : value.TextEs, pattern, LikePatterns.EscapeCharacter));
        }
        return query;
    }
}
