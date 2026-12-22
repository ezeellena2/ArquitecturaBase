using System.Globalization;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal sealed class FormEntryReader(ApplicationDbContext dbContext) : IFormEntryReader
{
    public Task<FormEntryDefinitionRow?> FindDefinitionAsync(Guid definitionId, Guid? versionId, CancellationToken cancellationToken)
    {
        var published = FormOfferableVersionQuery.PublishedVersions(dbContext);
        return dbContext.Set<BusinessFormDefinition>().AsNoTracking().Where(definition => definition.Id == definitionId)
            .Select(definition => new FormEntryDefinitionRow(definition.Id, definition.Prefix, definition.ActiveVersionId, definition.DeactivatedAtUtc != null,
                published.Where(version => version.Id == (versionId ?? definition.ActiveVersionId) && version.DefinitionId == definition.Id)
                    .Select(version => new FormEntryVersionRow(version.Id, version.Number, version.NameJson!, version.SubmitLabelJson!,
                        version.Culture!, version.SchemaJson)).FirstOrDefault())
            {
                Icon = definition.Icon,
                OriginalCulture = definition.Culture,
                StandardKey = definition.StandardKey,
                StandardBindingsJson = definition.StandardBindingsJson,
            }).SingleOrDefaultAsync(cancellationToken);
    }

    public Task<FormEntryVersionRow?> FindConversationVersionAsync(Guid definitionId, CancellationToken cancellationToken) =>
        FormOfferableVersionQuery.ConversationVersions(dbContext).Where(version => version.DefinitionId == definitionId)
            .Select(version => new FormEntryVersionRow(version.Id, version.Number, version.NameJson!, version.SubmitLabelJson!,
                version.Culture!, version.SchemaJson))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<FormCatalogSourceRow>> ListCatalogSourcesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await dbContext.Set<BusinessFormCatalog>().AsNoTracking().Where(catalog => ids.Contains(catalog.Id))
            .Select(catalog => new FormCatalogSourceRow(catalog.Id, catalog.NameJson, catalog.Kind.ToString(), catalog.Revision,
                catalog.IsActive, catalog.FiltersJson, catalog.ValueType.ToString(), catalog.FieldsJson, catalog.PresentationJson))
            .ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyList<FormEntryRecipientFilterRow>> ListRecipientFilterValuesAsync(Guid userId,
        IReadOnlyCollection<Guid> attributeIds, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Database.SqlQueryRaw<RecipientFilterSqlRow>("""
            WITH person AS MATERIALIZED (
                SELECT "ValuesJson" FROM "BusinessFormPersonData" WHERE "UserId" = {0}
            )
            SELECT attribute."Id", attribute."Key", attribute."NameJson"::text AS "NameJson",
                attribute."OriginalCulture", attribute."Type", attribute."SourceCatalogId", attribute."Position",
                attribute."IsActive", attribute."Revision", captured."Value", item."Id" IS NOT NULL AS "OptionBelongs"
            FROM "BusinessFormPersonAttributes" AS attribute
            LEFT JOIN person ON TRUE
            LEFT JOIN LATERAL (
                SELECT CASE WHEN jsonb_typeof(person."ValuesJson" -> attribute."Id"::text) = 'string'
                    THEN person."ValuesJson" ->> attribute."Id"::text END AS "Value"
            ) AS captured ON TRUE
            LEFT JOIN "BusinessFormCatalogItems" AS item ON item."CatalogId" = attribute."SourceCatalogId"
                AND item."Id" = CASE WHEN pg_input_is_valid(btrim(captured."Value"), 'uuid')
                    THEN btrim(captured."Value")::uuid END
            WHERE attribute."Id" = ANY ({1})
            """.ReplaceLineEndings("\n"), userId, attributeIds.ToArray()).ToArrayAsync(cancellationToken);

        return rows.Select(row => new FormEntryRecipientFilterRow(new(row.Id, row.Key, row.NameJson, row.OriginalCulture, row.Type,
            row.SourceCatalogId, row.Position, row.IsActive, row.Revision), row.Value, row.OptionBelongs)).ToArray();
    }

    public async Task<PagedResult<FormCatalogStoredItemRow>> ListItemsAsync(FormEntryItemsQuery query, CancellationToken cancellationToken)
    {
        var items = dbContext.Set<BusinessFormCatalogItem>().AsNoTracking().Where(item => item.CatalogId == query.CatalogId && item.IsActive);
        if (query.Containment is not null) items = items.Where(item => EF.Functions.JsonContains(item.FieldValuesJson, query.Containment));
        if (query.WithoutField is { } key)
        {
            // LD1-A: the options without a value in the field chosen first: the key is missing, null or an empty text.
            var nullValue = "{\"" + Guid.Parse(key).ToString("D") + "\":null}";
            var emptyValue = "{\"" + Guid.Parse(key).ToString("D") + "\":\"\"}";
            items = items.Where(item => !EF.Functions.JsonExists(item.FieldValuesJson, key)
                || EF.Functions.JsonContains(item.FieldValuesJson, nullValue) || EF.Functions.JsonContains(item.FieldValuesJson, emptyValue));
        }
        if (query.Ids is { } ids) items = items.Where(item => ids.Contains(item.Id));
        if (query.Search is not null)
        {
            var pattern = LikePatterns.Contains(query.Search);
            items = items.Where(item => EF.Functions.ILike(item.Code, pattern, LikePatterns.EscapeCharacter)
                || EF.Functions.ILike(item.TextEs!, pattern, LikePatterns.EscapeCharacter) || EF.Functions.ILike(item.TextEn!, pattern, LikePatterns.EscapeCharacter)
                || EF.Functions.ILike(item.DetailEs!, pattern, LikePatterns.EscapeCharacter) || EF.Functions.ILike(item.DetailEn!, pattern, LikePatterns.EscapeCharacter));
        }
        var total = await items.CountAsync(cancellationToken);
        var rows = await items.OrderBy(item => item.Position).ThenBy(item => item.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(item => new FormCatalogStoredItemRow(item.Id, item.CatalogId, item.Code, item.TextEs, item.TextEn,
                item.DetailEs, item.DetailEn, item.Position, item.IsActive, item.Value, item.FieldValuesJson))
            .ToListAsync(cancellationToken);
        return new(rows, query.Page, query.PageSize, total);
    }

    public async Task<IReadOnlyList<FormCatalogStoredItemRow>> ListSavedCatalogOptionsAsync(Guid catalogId, IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken) =>
        await dbContext.Set<BusinessFormCatalogItem>().AsNoTracking().Where(item => item.CatalogId == catalogId && ids.Contains(item.Id))
            .OrderBy(item => item.Position).ThenBy(item => item.Id)
            .Select(item => new FormCatalogStoredItemRow(item.Id, item.CatalogId, item.Code, item.TextEs, item.TextEn,
                item.DetailEs, item.DetailEn, item.Position, item.IsActive, item.Value, item.FieldValuesJson)).ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyList<FormCatalogStoredItemRow>> ListSavedOptionsAsync(IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken) =>
        ids.Count == 0 ? [] : await dbContext.Set<BusinessFormCatalogItem>().AsNoTracking().Where(item => ids.Contains(item.Id))
            .OrderBy(item => item.Position).ThenBy(item => item.Id)
            .Select(item => new FormCatalogStoredItemRow(item.Id, item.CatalogId, item.Code, item.TextEs, item.TextEn,
                item.DetailEs, item.DetailEn, item.Position, item.IsActive, item.Value, item.FieldValuesJson)).ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, string>> ListStatesAsync(IReadOnlyCollection<Guid> recordIds, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Set<BusinessFormRecord>().AsNoTracking().Where(record => recordIds.Contains(record.Id))
            .Select(record => new
            {
                record.Id,
                State = record.State.ToString(),
                ApprovalRequested = dbContext.Set<BusinessFormActionRun>().Any(run => run.RecordId == record.Id && run.Kind == "RequestApproval"
                    && (run.State == FormActionRunState.Waiting || run.State == FormActionRunState.Running || run.State == FormActionRunState.Completed)),
            })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.Id, row => FormEntryOutcomeRow.PresentedState(row.State, row.ApprovalRequested));
    }

    public async Task<IReadOnlyList<FormEntryGroupRow>> ListGroupsAsync(Guid catalogId, string? containment, Guid fieldId,
        CancellationToken cancellationToken) =>
        (await dbContext.Database.SqlQueryRaw<GroupSqlRow>("""
            SELECT NULLIF(item."FieldValuesJson" ->> {2}, '') AS "Value", COUNT(*)::integer AS "Count"
            FROM "BusinessFormCatalogItems" AS item
            WHERE item."CatalogId" = {0} AND item."IsActive" AND item."FieldValuesJson" @> {1}::jsonb
            GROUP BY 1
            """.ReplaceLineEndings("\n"), catalogId, containment ?? "{}", fieldId.ToString("D")).ToListAsync(cancellationToken))
        .Select(row => new FormEntryGroupRow(row.Value, row.Count)).ToArray();

    public Task<PagedResult<FormCatalogFilterOptionResponse>> ListPeopleAsync(Guid recipientUserId, FormCatalogFilterDefinition filters,
        FormEntryItemsQuery query, CancellationToken cancellationToken) =>
        FormCatalogFilterSql.WithConnectionAsync(dbContext, async connection =>
        {
            var (conditions, parameters) = FormCatalogFilterSql.Conditions(filters, recipientUserId);
            var textExpression = FormCatalogFilterSql.DisplayExpression(filters.TextColumn!);
            var detailExpression = filters.DetailColumn is null ? "NULL::text" : FormCatalogFilterSql.DisplayExpression(filters.DetailColumn);
            if (query.Ids is { } ids)
            {
                conditions.Add("users.\"Id\" = ANY(@ids)");
                parameters.Add(("ids", ids.ToArray()));
            }
            if (query.Search is not null)
            {
                conditions.Add($"({textExpression} ILIKE @search ESCAPE E'\\\\' OR {detailExpression} ILIKE @search ESCAPE E'\\\\')");
                parameters.Add(("search", LikePatterns.Contains(query.Search)));
            }
            var where = conditions.Count == 0 ? string.Empty : " WHERE " + string.Join(" AND ", conditions);
            var direction = filters.SortDescending ? "DESC" : "ASC";

            await using var count = connection.CreateCommand();
            count.CommandText = $"SELECT COUNT(*) FROM ({FormCatalogFilterSql.UsersSql}) AS users{where}";
            count.CommandTimeout = FormCatalogFilterSql.CommandTimeoutSeconds;
            foreach (var parameter in parameters) FormCatalogFilterSql.AddParameter(count, parameter.Name, parameter.Value);
            var total = Convert.ToInt32(await count.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);

            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                SELECT users."Id", {textExpression} AS "Text", {detailExpression} AS "Detail"
                FROM ({FormCatalogFilterSql.UsersSql}) AS users{where}
                ORDER BY {FormCatalogFilterSql.SortExpression(filters.SortColumn!)} {direction}, users."Id" ASC
                OFFSET @offset LIMIT @limit
                """;
            command.CommandTimeout = FormCatalogFilterSql.CommandTimeoutSeconds;
            foreach (var parameter in parameters) FormCatalogFilterSql.AddParameter(command, parameter.Name, parameter.Value);
            FormCatalogFilterSql.AddParameter(command, "offset", (query.Page - 1) * query.PageSize);
            FormCatalogFilterSql.AddParameter(command, "limit", query.PageSize);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var rows = new List<FormCatalogFilterOptionResponse>(query.PageSize);
            while (await reader.ReadAsync(cancellationToken))
                rows.Add(new(reader.GetGuid(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2)));
            return new PagedResult<FormCatalogFilterOptionResponse>(rows, query.Page, query.PageSize, total);
        }, cancellationToken);

    public Task<FormEntryOutcomeRow?> FindOutcomeAsync(Guid recordId, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormRecord>().AsNoTracking().Where(record => record.Id == recordId)
            .Select(record => new FormEntryOutcomeRow(record.SubmittedAtUtc, record.State.ToString(),
                dbContext.Set<BusinessFormActionRun>().Any(run => run.RecordId == record.Id && run.Kind == "RequestApproval"
                    && (run.State == FormActionRunState.Waiting || run.State == FormActionRunState.Running || run.State == FormActionRunState.Completed))))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<FormEntryOriginRow>> ListOriginsAsync(IReadOnlyCollection<Guid> sourceReceiptIds, CancellationToken cancellationToken) =>
        await dbContext.Set<BusinessFormRecord>().AsNoTracking().Where(record => record.EnteredInApp && sourceReceiptIds.Contains(record.SourceReceiptId))
            .Select(record => new FormEntryOriginRow(record.SourceReceiptId, record.ActorUserId,
                dbContext.Users.Where(user => user.Id == record.ActorUserId).Select(user => user.DisplayName).FirstOrDefault(), record.SubmittedAtUtc))
            .ToListAsync(cancellationToken);

    private sealed class GroupSqlRow
    {
        public string? Value { get; init; }
        public int Count { get; init; }
    }

    private sealed class RecipientFilterSqlRow
    {
        public Guid Id { get; init; }
        public string Key { get; init; } = "";
        public string NameJson { get; init; } = "";
        public string OriginalCulture { get; init; } = "";
        public string Type { get; init; } = "";
        public Guid? SourceCatalogId { get; init; }
        public int Position { get; init; }
        public bool IsActive { get; init; }
        public long Revision { get; init; }
        public string? Value { get; init; }
        public bool OptionBelongs { get; init; }
    }
}
