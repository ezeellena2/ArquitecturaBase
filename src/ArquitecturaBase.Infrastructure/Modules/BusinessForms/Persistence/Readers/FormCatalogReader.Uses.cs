using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal sealed partial class FormCatalogReader
{
    // Every historical or active reference to each requested catalog, its options or its extra fields (BC1-A): forms (drafts,
    // all versions, deleted forms, filters, groupBy, conditions, document reading lookups and assistant proposal evidence),
    // responses (references, sealed catalog fields, typed values, JSON values and capture origins), all rule revisions, all
    // suggestion revisions, other catalogs' fields and option values, and person attributes or person data (deleted accounts
    // included). Returns one row per usage kind in priority order, with the first item to name and its counts.
    // A5: each kind reads its own range of the index by (CatalogId, TargetKind), and responses come from the counts the index keeps
    // per form (FormCatalogResponseCountSql): the references a catalog's responses leave are never read.
    public async Task<IReadOnlyList<FormCatalogUsageRow>> ListUsesAsync(IReadOnlyCollection<Guid> catalogIds,
        CancellationToken cancellationToken)
    {
        if (catalogIds.Count == 0) return [];
        return await dbContext.Database.SqlQueryRaw<FormCatalogUsageRow>("""
            WITH requested("CatalogId", "Order") AS (
                SELECT u."CatalogId", u."Order"
                FROM UNNEST({0}::uuid[]) WITH ORDINALITY AS u("CatalogId", "Order")
            ), catalog_references AS NOT MATERIALIZED (
                SELECT ref.*
                FROM "BusinessFormCatalogReferences" AS ref
                JOIN requested AS r ON r."CatalogId" = ref."CatalogId"
                WHERE ref."TargetKind" BETWEEN 1 AND 8
            ),
            response_counts("CatalogId", "DefinitionId", "Responses") AS (
                SELECT counts."CatalogId", counts."DefinitionId", counts."Responses"
                FROM "BusinessFormCatalogResponseCounts" AS counts
                JOIN requested AS r ON r."CatalogId" = counts."CatalogId"
            ),
            version_hits("CatalogId", "DefinitionId", "VersionId") AS (
                SELECT DISTINCT "CatalogId", "SubTargetId", "TargetId" FROM catalog_references
                WHERE "TargetKind" = 2
            ),
            form_hits("CatalogId", "DefinitionId") AS (
                SELECT "CatalogId", "TargetId" FROM catalog_references WHERE "TargetKind" = 1
                UNION
                SELECT "CatalogId", "DefinitionId" FROM version_hits
            ),
            rule_hits("CatalogId", "DefinitionId") AS (
                SELECT DISTINCT "CatalogId", "SubTargetId" FROM catalog_references WHERE "TargetKind" = 3
            ),
            suggestion_hits("CatalogId", "DefinitionId") AS (
                SELECT DISTINCT "CatalogId", "SubTargetId" FROM catalog_references WHERE "TargetKind" = 4
            ),
            catalog_hits("CatalogId", "OtherCatalogId") AS (
                SELECT "CatalogId", "TargetId" FROM catalog_references WHERE "TargetKind" = 5
                UNION
                SELECT "CatalogId", "SubTargetId" FROM catalog_references WHERE "TargetKind" = 6 AND "SubTargetId" <> "CatalogId"
            ),
            people_hits("CatalogId", "HitId", "NameJson", "Priority", "Position") AS (
                SELECT DISTINCT ref."CatalogId", COALESCE(attr."Id", ref."TargetId"), attr."NameJson"::text,
                    CASE WHEN attr."Id" IS NULL THEN 2 WHEN attr."IsActive" THEN 0 ELSE 1 END,
                    COALESCE(attr."Position", 2147483647)
                FROM (
                    -- One range of the index per kind: with IN (7, 8) PostgreSQL may read the whole index table instead.
                    SELECT * FROM catalog_references WHERE "TargetKind" = 7
                    UNION ALL
                    SELECT * FROM catalog_references WHERE "TargetKind" = 8
                ) AS ref
                LEFT JOIN "BusinessFormPersonAttributes" AS attr
                  ON attr."Id" = CASE WHEN ref."TargetKind" = 7 THEN ref."TargetId" ELSE ref."SubjectId" END
            )
            SELECT r."CatalogId" AS "CatalogId", u."Kind" AS "Kind", u."NameJson" AS "NameJson",
                u."Count" AS "Count", u."VersionCount" AS "VersionCount", u."ResponseCount" AS "ResponseCount"
            FROM requested AS r
            CROSS JOIN LATERAL (
                SELECT 'forms' AS "Kind", 1 AS "Rank", ff."NameJson" AS "NameJson", ff."Count" AS "Count",
                    (SELECT COUNT(*)::integer FROM version_hits AS vh
                     WHERE vh."CatalogId" = r."CatalogId" AND vh."DefinitionId" = ff."FirstId") AS "VersionCount",
                    COALESCE((SELECT rc."Responses" FROM response_counts AS rc
                     WHERE rc."CatalogId" = r."CatalogId" AND rc."DefinitionId" = ff."FirstId"), 0) AS "ResponseCount"
                FROM (
                    SELECT (ARRAY_AGG(d."Id" ORDER BY d."IsDeleted" ASC, d."CreatedAtUtc" ASC, d."Id" ASC))[1] AS "FirstId",
                        (ARRAY_AGG(d."NameJson"::text ORDER BY d."IsDeleted" ASC, d."CreatedAtUtc" ASC, d."Id" ASC))[1] AS "NameJson",
                        COUNT(*)::integer AS "Count"
                    FROM form_hits AS fh
                    JOIN "FormDefinitions" AS d ON d."Id" = fh."DefinitionId"
                    WHERE fh."CatalogId" = r."CatalogId"
                    HAVING COUNT(*) > 0
                ) AS ff
                UNION ALL
                SELECT 'records', 2,
                    (ARRAY_AGG(d."NameJson"::text ORDER BY d."IsDeleted" ASC, d."CreatedAtUtc" ASC, d."Id" ASC))[1],
                    SUM(rc."Responses")::integer, 0, 0
                FROM response_counts AS rc
                JOIN "FormDefinitions" AS d ON d."Id" = rc."DefinitionId"
                WHERE rc."CatalogId" = r."CatalogId"
                HAVING COUNT(*) > 0
                UNION ALL
                SELECT 'rules', 3,
                    (ARRAY_AGG(d."NameJson"::text ORDER BY d."IsDeleted" ASC, d."CreatedAtUtc" ASC, d."Id" ASC))[1],
                    COUNT(DISTINCT rl."DefinitionId")::integer, 0, 0
                FROM rule_hits AS rl
                JOIN "FormDefinitions" AS d ON d."Id" = rl."DefinitionId"
                WHERE rl."CatalogId" = r."CatalogId"
                HAVING COUNT(*) > 0
                UNION ALL
                SELECT 'suggestions', 4,
                    (ARRAY_AGG(d."NameJson"::text ORDER BY d."IsDeleted" ASC, d."CreatedAtUtc" ASC, d."Id" ASC))[1],
                    COUNT(DISTINCT sh."DefinitionId")::integer, 0, 0
                FROM suggestion_hits AS sh
                JOIN "FormDefinitions" AS d ON d."Id" = sh."DefinitionId"
                WHERE sh."CatalogId" = r."CatalogId"
                HAVING COUNT(*) > 0
                UNION ALL
                SELECT 'catalogs', 5,
                    (ARRAY_AGG(other."NameJson"::text ORDER BY other."IsActive" DESC, other."CreatedAtUtc" ASC, other."Id" ASC))[1],
                    COUNT(*)::integer, 0, 0
                FROM catalog_hits AS ch
                JOIN "BusinessFormCatalogs" AS other ON other."Id" = ch."OtherCatalogId"
                WHERE ch."CatalogId" = r."CatalogId"
                HAVING COUNT(*) > 0
                UNION ALL
                SELECT 'people', 6,
                    (ARRAY_AGG(ph."NameJson" ORDER BY ph."Priority" ASC, ph."Position" ASC, ph."HitId" ASC))[1],
                    COUNT(DISTINCT ph."HitId")::integer, 0, 0
                FROM people_hits AS ph
                WHERE ph."CatalogId" = r."CatalogId"
                HAVING COUNT(*) > 0
            ) AS u
            ORDER BY r."Order", u."Rank"
            """, catalogIds.ToArray()).ToListAsync(cancellationToken);
    }
}
