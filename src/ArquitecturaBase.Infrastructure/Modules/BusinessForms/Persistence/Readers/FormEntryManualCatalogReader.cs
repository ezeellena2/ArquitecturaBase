using System.Text.Json;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal sealed class FormEntryManualCatalogReader(ApplicationDbContext dbContext) : IFormEntryManualCatalogReader
{
    public async Task<FormEntryManualCatalogBatchRow> FindAsync(IReadOnlyList<FormEntryManualOptionProbe> probes,
        IReadOnlyList<FormEntrySavedGroupProbe> saved, CancellationToken cancellationToken)
    {
        if (probes.Count == 0 && saved.Count == 0) return new([], []);

        var batch = await dbContext.Database.SqlQueryRaw<BatchJsonRow>(ReadBatchSql, JsonSerializer.Serialize(probes),
            JsonSerializer.Serialize(saved)).SingleAsync(cancellationToken);
        return new(ReadRows<FormEntryManualOptionRow>(batch.Options), ReadRows<FormEntrySavedGroupRow>(batch.SavedGroups));
    }

    // Counts are bounded per question. The default may be outside that probe, so it has its own lookup with the same filters.
    // The saved branches use the requested IDs even when inactive. Only rows returned to the caller are hydrated.
    private const string ReadBatchSql = """
        WITH probes AS (
            SELECT * FROM jsonb_to_recordset({0}::jsonb) AS probe(
                "FieldId" uuid, "CatalogId" uuid, "Containment" text, "MinimumSelected" integer, "DefaultOptionId" uuid,
                "PresentationSources" jsonb)
        ), saved_requests AS (
            SELECT * FROM jsonb_to_recordset({1}::jsonb) AS request(
                "FieldId" uuid, "CatalogId" uuid, "GroupByFieldId" uuid, "GroupSourceCatalogId" uuid, "ItemIds" uuid[])
        ), candidates AS (
            SELECT probe."FieldId", counted."CappedCount", probe."PresentationSources",
                CASE WHEN counted."CappedCount" < probe."MinimumSelected" THEN NULL
                     WHEN counted."CappedCount" = 1 THEN counted."SingleId" ELSE chosen_default."Id" END AS "OptionId"
            FROM probes AS probe
            CROSS JOIN LATERAL (
                SELECT count(*)::integer AS "CappedCount", (array_agg(limited."Id"))[1] AS "SingleId"
                FROM (
                    SELECT item."Id"
                    FROM "BusinessFormCatalogItems" AS item
                    WHERE item."CatalogId" = probe."CatalogId" AND item."IsActive"
                        AND (probe."Containment" IS NULL OR item."FieldValuesJson" @> probe."Containment"::jsonb)
                    ORDER BY item."Position", item."Id"
                    LIMIT greatest(2, probe."MinimumSelected")
                ) AS limited
            ) AS counted
            LEFT JOIN "BusinessFormCatalogItems" AS chosen_default ON counted."CappedCount" > 1
                AND counted."CappedCount" >= probe."MinimumSelected"
                AND chosen_default."Id" = probe."DefaultOptionId" AND chosen_default."CatalogId" = probe."CatalogId"
                AND chosen_default."IsActive"
                AND (probe."Containment" IS NULL OR chosen_default."FieldValuesJson" @> probe."Containment"::jsonb)
        ), presentation_labels AS (
            SELECT DISTINCT candidate."FieldId", label_item."Id"
            FROM candidates AS candidate
            JOIN "BusinessFormCatalogItems" AS item ON item."Id" = candidate."OptionId"
            CROSS JOIN LATERAL jsonb_to_recordset(candidate."PresentationSources") AS source(
                "CatalogFieldId" uuid, "SourceCatalogId" uuid)
            CROSS JOIN LATERAL (
                SELECT item."FieldValuesJson" ->> source."CatalogFieldId"::text AS "Value"
            ) AS field
            JOIN "BusinessFormCatalogItems" AS label_item ON label_item."CatalogId" = source."SourceCatalogId"
                AND label_item."Id" = CASE WHEN pg_input_is_valid(field."Value", 'uuid') THEN field."Value"::uuid END
        ), saved_groups AS (
            SELECT request."FieldId", item."Id" AS "ItemId", field."GroupValue", label_item."Id" AS "LabelId"
            FROM saved_requests AS request
            JOIN "BusinessFormCatalogItems" AS item ON item."CatalogId" = request."CatalogId"
                AND item."Id" = ANY(request."ItemIds")
            CROSS JOIN LATERAL (
                SELECT CASE WHEN jsonb_typeof(item."FieldValuesJson" -> request."GroupByFieldId"::text) = 'string'
                    THEN NULLIF(item."FieldValuesJson" ->> request."GroupByFieldId"::text, '') END AS "GroupValue"
            ) AS field
            LEFT JOIN "BusinessFormCatalogItems" AS label_item ON label_item."CatalogId" = request."GroupSourceCatalogId"
                AND label_item."Id" = CASE WHEN pg_input_is_valid(field."GroupValue", 'uuid') THEN field."GroupValue"::uuid END
                AND label_item."Id"::text = lower(btrim(field."GroupValue"))
        ), wanted_items AS (
            SELECT "OptionId" AS "Id" FROM candidates WHERE "OptionId" IS NOT NULL
            UNION SELECT "Id" FROM presentation_labels
            UNION SELECT "LabelId" FROM saved_groups WHERE "LabelId" IS NOT NULL
        ), hydrated AS (
            SELECT item."Id", item."Position", json_build_object(
                'Id', item."Id", 'CatalogId', item."CatalogId", 'Code', item."Code",
                'TextEs', item."TextEs", 'TextEn', item."TextEn", 'DetailEs', item."DetailEs", 'DetailEn', item."DetailEn",
                'Position', item."Position", 'IsActive', item."IsActive", 'Value', item."Value",
                'FieldValuesJson', item."FieldValuesJson"::text) AS "Payload"
            FROM wanted_items AS wanted
            JOIN "BusinessFormCatalogItems" AS item ON item."Id" = wanted."Id"
        )
        SELECT
            (SELECT json_agg(option_row)::text
             FROM (
                 SELECT candidate."FieldId", candidate."CappedCount", option_item."Payload" AS "Option",
                     COALESCE((SELECT json_agg(label_item."Payload" ORDER BY label_item."Position", label_item."Id")
                         FROM presentation_labels AS label
                         JOIN hydrated AS label_item ON label_item."Id" = label."Id"
                         WHERE label."FieldId" = candidate."FieldId"), '[]'::json) AS "PresentationItems"
                 FROM candidates AS candidate
                 LEFT JOIN hydrated AS option_item ON option_item."Id" = candidate."OptionId"
             ) AS option_row) AS "Options",
            (SELECT json_agg(saved_row)::text
             FROM (
                 SELECT saved."FieldId", saved."ItemId", saved."GroupValue", label_item."Payload" AS "GroupSourceItem"
                 FROM saved_groups AS saved
                 LEFT JOIN hydrated AS label_item ON label_item."Id" = saved."LabelId"
             ) AS saved_row) AS "SavedGroups"
        """;

    private static T[] ReadRows<T>(string? json) => json is null ? []
        : JsonSerializer.Deserialize<T[]>(json) ?? throw new InvalidOperationException("The Manual catalog batch is invalid.");

    private sealed class BatchJsonRow
    {
        public string? Options { get; init; }
        public string? SavedGroups { get; init; }
        public override string ToString() => "BatchJsonRow { Content = [REDACTED] }";
    }
}
