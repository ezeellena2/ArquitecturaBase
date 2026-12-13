using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal sealed partial class FormCatalogReader
{
    // What keeps each requested option from being deleted, in the request order and then records, options, people, forms. An
    // item id is unique, so finding it as a value is finding a reference to it, and the reference index holds each one by
    // (CatalogId, ReferenceId) (A5): a response that holds it, another option's field, a person's data, or the draft, the active
    // version, the active rules or the active suggestions of a form not deleted. Every writer of those takes the catalog's lock,
    // which the deletion holds, so no reference arrives between this read and the deletion.
    public async Task<IReadOnlyList<FormCatalogItemUsageRow>> ListItemUsesAsync(Guid catalogId, IReadOnlyCollection<Guid> itemIds,
        CancellationToken cancellationToken) => await dbContext.Database.SqlQueryRaw<FormCatalogItemUsageRow>("""
            SELECT requested."ItemId" AS "ItemId", usage."Kind" AS "Kind"
            FROM UNNEST({1}::uuid[]) WITH ORDINALITY AS requested("ItemId", "Order")
            CROSS JOIN LATERAL jsonb_build_object('id', requested."ItemId"::text) AS item(vars)
            CROSS JOIN LATERAL (
                SELECT 'records' AS "Kind", 1 AS "Rank" WHERE EXISTS (
                    SELECT 1 FROM "BusinessFormCatalogReferences" AS hit
                    WHERE hit."CatalogId" = {0} AND hit."ReferenceId" = requested."ItemId" AND hit."TargetKind" BETWEEN 9 AND 12)
                UNION ALL
                SELECT 'options', 2 WHERE EXISTS (
                    SELECT 1 FROM "BusinessFormCatalogReferences" AS hit
                    JOIN "BusinessFormCatalogItems" AS other ON other."Id" = hit."TargetId"
                    WHERE hit."CatalogId" = {0} AND hit."ReferenceId" = requested."ItemId" AND hit."TargetKind" = 6
                      AND jsonb_path_exists(other."FieldValuesJson", '$.* ? (@ == $id)', item.vars))
                UNION ALL
                SELECT 'people', 3 WHERE EXISTS (
                    SELECT 1 FROM "BusinessFormCatalogReferences" AS hit
                    WHERE hit."CatalogId" = {0} AND hit."ReferenceId" = requested."ItemId" AND hit."TargetKind" = 8)
                UNION ALL
                SELECT 'forms', 4 WHERE EXISTS (
                    SELECT 1 FROM "BusinessFormCatalogReferences" AS hit
                    JOIN "FormDefinitions" AS definition ON definition."Id" = COALESCE(hit."SubTargetId", hit."TargetId")
                    WHERE hit."CatalogId" = {0} AND hit."ReferenceId" = requested."ItemId" AND hit."TargetKind" BETWEEN 1 AND 4
                      AND NOT definition."IsDeleted"
                      AND (hit."TargetKind" = 1 OR hit."TargetId" = definition."ActiveVersionId" AND hit."TargetKind" = 2
                        OR hit."TargetId" = definition."ActiveRuleSetId" AND hit."TargetKind" = 3
                        OR hit."TargetId" = definition."ActiveSuggestionSetId" AND hit."TargetKind" = 4))
            ) AS usage
            ORDER BY requested."Order", usage."Rank"
            """, catalogId, itemIds.ToArray()).ToListAsync(cancellationToken);
}
