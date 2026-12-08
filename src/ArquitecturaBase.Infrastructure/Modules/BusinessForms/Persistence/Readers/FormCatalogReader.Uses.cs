using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal sealed partial class FormCatalogReader
{
    private const string UuidPattern = "^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$";

    // Every historical or active reference to each requested catalog, its options or its extra fields (BC1-A): forms (drafts,
    // all versions, deleted forms, filters, groupBy, conditions, document reading lookups and assistant proposal evidence),
    // responses (references, sealed catalog fields, typed values, JSON values and capture origins), all rule revisions, all
    // suggestion revisions, other catalogs' fields and option values, and person attributes or person data (deleted accounts
    // included). Returns one row per usage kind in priority order, with the first item to name and its counts.
    public async Task<IReadOnlyList<FormCatalogUsageRow>> ListUsesAsync(IReadOnlyCollection<Guid> catalogIds,
        CancellationToken cancellationToken)
    {
        if (catalogIds.Count == 0) return [];
        return await dbContext.Database.SqlQueryRaw<FormCatalogUsageRow>("""
            WITH requested("CatalogId", "Order") AS (
                SELECT u."CatalogId", u."Order"
                FROM UNNEST({0}::uuid[]) WITH ORDINALITY AS u("CatalogId", "Order")
            ),
            identities("CatalogId", "RefId") AS (
                SELECT r."CatalogId", r."CatalogId"
                FROM requested AS r
                UNION
                SELECT item."CatalogId", item."Id"
                FROM "BusinessFormCatalogItems" AS item
                WHERE item."CatalogId" = ANY({0}::uuid[])
                UNION
                SELECT cat."Id", (CASE WHEN (f.value ->> 'id') ~ {1} THEN (f.value ->> 'id')::uuid END)
                FROM "BusinessFormCatalogs" AS cat
                CROSS JOIN LATERAL jsonb_array_elements(COALESCE(cat."FieldsJson", jsonb_build_array())) AS f(value)
                WHERE cat."Id" = ANY({0}::uuid[]) AND (f.value ->> 'id') ~ {1}
            ),
            record_hits("CatalogId", "DefinitionId", "RecordId") AS (
                SELECT ref."CatalogId", ref."DefinitionId", ref."RecordId"
                FROM "BusinessFormRecordReferences" AS ref
                WHERE ref."CatalogId" = ANY({0}::uuid[])
                UNION
                SELECT id."CatalogId", ref."DefinitionId", ref."RecordId"
                FROM "BusinessFormRecordReferences" AS ref
                JOIN identities AS id ON id."RefId" = ref."ItemId"
                UNION
                SELECT id."CatalogId", ref."DefinitionId", ref."RecordId"
                FROM "BusinessFormRecordReferences" AS ref
                CROSS JOIN LATERAL jsonb_path_query(ref."FieldValuesJson", '$.** ? (@.type() == "string")') AS s(value)
                JOIN identities AS id ON id."RefId" = (CASE WHEN (s.value #>> ARRAY[]::text[]) ~ {1} THEN (s.value #>> ARRAY[]::text[])::uuid END)
                WHERE ref."FieldValuesJson" IS NOT NULL AND (s.value #>> ARRAY[]::text[]) ~ {1}
                UNION
                SELECT rcf."CatalogId", rcf."DefinitionId",
                    COALESCE((
                        SELECT r."Id"
                        FROM "BusinessFormRecords" AS r
                        WHERE r."DefinitionId" = rcf."DefinitionId" AND r."Number" = rcf."RecordNumber"
                        ORDER BY r."CreatedAtUtc" ASC
                        LIMIT 1
                    ), rcf."Id")
                FROM "BusinessFormRecordCatalogFields" AS rcf
                WHERE rcf."CatalogId" = ANY({0}::uuid[])
                UNION
                SELECT id."CatalogId", rv."DefinitionId", rv."RecordId"
                FROM "BusinessFormRecordValues" AS rv
                JOIN identities AS id ON id."RefId" = rv."ChoiceId"
                WHERE rv."ChoiceId" IS NOT NULL
                UNION
                SELECT id."CatalogId", rv."DefinitionId", rv."RecordId"
                FROM "BusinessFormRecordValues" AS rv
                JOIN identities AS id ON id."RefId" = (CASE WHEN rv."TextValue" ~ {1} THEN rv."TextValue"::uuid END)
                WHERE rv."TextValue" IS NOT NULL AND rv."TextValue" ~ {1}
                UNION
                SELECT id."CatalogId", rec."DefinitionId", rec."Id"
                FROM "BusinessFormRecords" AS rec
                CROSS JOIN LATERAL jsonb_path_query(rec."ValuesJson", '$.** ? (@.type() == "string")') AS s(value)
                JOIN identities AS id ON id."RefId" = (CASE WHEN (s.value #>> ARRAY[]::text[]) ~ {1} THEN (s.value #>> ARRAY[]::text[])::uuid END)
                WHERE (s.value #>> ARRAY[]::text[]) ~ {1}
                UNION
                SELECT id."CatalogId", rec."DefinitionId", rec."Id"
                FROM "BusinessFormRecords" AS rec
                CROSS JOIN LATERAL jsonb_path_query(rec."CaptureOriginJson", '$.** ? (@.type() == "string")') AS s(value)
                JOIN identities AS id ON id."RefId" = (CASE WHEN (s.value #>> ARRAY[]::text[]) ~ {1} THEN (s.value #>> ARRAY[]::text[])::uuid END)
                WHERE rec."CaptureOriginJson" IS NOT NULL AND (s.value #>> ARRAY[]::text[]) ~ {1}
            ),
            version_hits("CatalogId", "DefinitionId", "VersionId") AS (
                SELECT id."CatalogId", v."DefinitionId", v."Id"
                FROM "BusinessFormVersions" AS v
                CROSS JOIN LATERAL jsonb_path_query(
                    jsonb_build_array(v."SchemaJson", COALESCE(v."DocumentReadingJson", jsonb_build_array())),
                    '$.** ? (@.type() == "string")') AS s(value)
                JOIN identities AS id ON id."RefId" = (CASE WHEN (s.value #>> ARRAY[]::text[]) ~ {1} THEN (s.value #>> ARRAY[]::text[])::uuid END)
                WHERE (s.value #>> ARRAY[]::text[]) ~ {1}
                GROUP BY id."CatalogId", v."DefinitionId", v."Id"
            ),
            draft_hits("CatalogId", "DefinitionId") AS (
                SELECT id."CatalogId", d."Id"
                FROM "FormDefinitions" AS d
                CROSS JOIN LATERAL jsonb_path_query(
                    jsonb_build_array(d."SchemaJson", COALESCE(d."DocumentReadingJson", jsonb_build_array()), COALESCE(d."ProposalEvidenceJson", jsonb_build_array())),
                    '$.** ? (@.type() == "string")') AS s(value)
                JOIN identities AS id ON id."RefId" = (CASE WHEN (s.value #>> ARRAY[]::text[]) ~ {1} THEN (s.value #>> ARRAY[]::text[])::uuid END)
                WHERE (s.value #>> ARRAY[]::text[]) ~ {1}
                GROUP BY id."CatalogId", d."Id"
            ),
            form_hits("CatalogId", "DefinitionId") AS (
                SELECT "CatalogId", "DefinitionId" FROM draft_hits
                UNION
                SELECT "CatalogId", "DefinitionId" FROM version_hits
            ),
            rule_hits("CatalogId", "DefinitionId") AS (
                SELECT id."CatalogId", rs."DefinitionId"
                FROM "BusinessFormRuleSets" AS rs
                CROSS JOIN LATERAL jsonb_path_query(
                    jsonb_build_array(rs."RulesJson", rs."QuestionSchemaJson"),
                    '$.** ? (@.type() == "string")') AS s(value)
                JOIN identities AS id ON id."RefId" = (CASE WHEN (s.value #>> ARRAY[]::text[]) ~ {1} THEN (s.value #>> ARRAY[]::text[])::uuid END)
                WHERE (s.value #>> ARRAY[]::text[]) ~ {1}
                GROUP BY id."CatalogId", rs."DefinitionId"
            ),
            suggestion_hits("CatalogId", "DefinitionId") AS (
                SELECT id."CatalogId", ss."DefinitionId"
                FROM "BusinessFormSuggestions" AS ss
                CROSS JOIN LATERAL jsonb_path_query(ss."SuggestionsJson", '$.** ? (@.type() == "string")') AS s(value)
                JOIN identities AS id ON id."RefId" = (CASE WHEN (s.value #>> ARRAY[]::text[]) ~ {1} THEN (s.value #>> ARRAY[]::text[])::uuid END)
                WHERE (s.value #>> ARRAY[]::text[]) ~ {1}
                GROUP BY id."CatalogId", ss."DefinitionId"
            ),
            catalog_hits("CatalogId", "OtherCatalogId") AS (
                SELECT r."CatalogId", other."Id"
                FROM "BusinessFormCatalogs" AS other
                CROSS JOIN LATERAL jsonb_array_elements(COALESCE(other."FieldsJson", jsonb_build_array())) AS f(value)
                JOIN requested AS r ON r."CatalogId" = (CASE WHEN (f.value ->> 'sourceCatalogId') ~ {1} THEN (f.value ->> 'sourceCatalogId')::uuid END)
                WHERE other."FieldsJson" IS NOT NULL AND (f.value ->> 'sourceCatalogId') ~ {1} AND other."Id" <> r."CatalogId"
                UNION
                SELECT id."CatalogId", other_item."CatalogId"
                FROM "BusinessFormCatalogItems" AS other_item
                CROSS JOIN LATERAL jsonb_path_query(other_item."FieldValuesJson", '$.* ? (@.type() == "string")') AS s(value)
                JOIN identities AS id ON id."RefId" = (CASE WHEN (s.value #>> ARRAY[]::text[]) ~ {1} THEN (s.value #>> ARRAY[]::text[])::uuid END)
                WHERE (s.value #>> ARRAY[]::text[]) ~ {1} AND other_item."CatalogId" <> id."CatalogId"
            ),
            people_hits("CatalogId", "HitId", "NameJson", "Priority", "Position") AS (
                SELECT attr."SourceCatalogId", attr."Id", attr."NameJson"::text,
                    CASE WHEN attr."IsActive" THEN 0 ELSE 1 END, attr."Position"
                FROM "BusinessFormPersonAttributes" AS attr
                WHERE attr."SourceCatalogId" = ANY({0}::uuid[])
                UNION ALL
                SELECT id."CatalogId", COALESCE(attr."Id", pd."Id"), attr."NameJson"::text,
                    CASE WHEN attr."Id" IS NULL THEN 2 WHEN attr."IsActive" THEN 0 ELSE 1 END,
                    COALESCE(attr."Position", 2147483647)
                FROM "BusinessFormPersonData" AS pd
                CROSS JOIN LATERAL jsonb_each_text(pd."ValuesJson") AS kv("AttrKey", "ValText")
                JOIN identities AS id ON id."RefId" = (CASE WHEN kv."ValText" ~ {1} THEN kv."ValText"::uuid END)
                LEFT JOIN "BusinessFormPersonAttributes" AS attr ON attr."Id" = (CASE WHEN kv."AttrKey" ~ {1} THEN kv."AttrKey"::uuid END)
                WHERE kv."ValText" ~ {1}
            )
            SELECT r."CatalogId" AS "CatalogId", u."Kind" AS "Kind", u."NameJson" AS "NameJson",
                u."Count" AS "Count", u."VersionCount" AS "VersionCount", u."ResponseCount" AS "ResponseCount"
            FROM requested AS r
            CROSS JOIN LATERAL (
                SELECT 'forms' AS "Kind", 1 AS "Rank", ff."NameJson" AS "NameJson", ff."Count" AS "Count",
                    (SELECT COUNT(*)::integer FROM version_hits AS vh
                     WHERE vh."CatalogId" = r."CatalogId" AND vh."DefinitionId" = ff."FirstId") AS "VersionCount",
                    (SELECT COUNT(DISTINCT rh."RecordId")::integer FROM record_hits AS rh
                     WHERE rh."CatalogId" = r."CatalogId" AND rh."DefinitionId" = ff."FirstId") AS "ResponseCount"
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
                    COUNT(DISTINCT rh."RecordId")::integer, 0, 0
                FROM record_hits AS rh
                JOIN "FormDefinitions" AS d ON d."Id" = rh."DefinitionId"
                WHERE rh."CatalogId" = r."CatalogId"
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
            """, catalogIds.ToArray(), UuidPattern).ToListAsync(cancellationToken);
    }
}
