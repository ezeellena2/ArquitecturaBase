using System.Text.Json;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal sealed partial class FormCatalogReader
{
    public async Task<FormCatalogDetailSummary> FindDefaultDetailSummaryAsync(Guid catalogId, IReadOnlyCollection<Guid> fieldIds,
        IReadOnlyList<string> cultures, CancellationToken cancellationToken)
    {
        var counts = await dbContext.Database.SqlQueryRaw<FieldValueCount>("""
            SELECT key::uuid AS "FieldId", count(*)::integer AS "Count"
            FROM "BusinessFormCatalogItems" AS item
            CROSS JOIN LATERAL jsonb_object_keys(item."FieldValuesJson") AS value(key)
            WHERE item."CatalogId" = {0} AND key = ANY({1}::text[])
            GROUP BY key
            """, catalogId, fieldIds.Select(id => id.ToString("D")).ToArray())
            .ToDictionaryAsync(value => value.FieldId, value => value.Count, cancellationToken);
        var checks = await dbContext.Database.SqlQueryRaw<DefaultCheckRow>(DefaultPresentationCheckSql, catalogId, cultures.ToArray(),
            BusinessFormCatalogItem.MaxTextLength, BusinessFormCatalogItem.MaxDetailLength).ToListAsync(cancellationToken);
        return new(counts, new(cultures.Select(culture =>
        {
            var check = checks.Single(value => value.Culture == culture);
            return new FormCatalogPresentationCultureCheckResponse(culture, check.TitleCount, Examples(check.TitleExamplesJson),
                check.DescriptionCount, Examples(check.DescriptionExamplesJson));
        }).ToArray()));
    }

    private static FormCatalogPresentationExample[] Examples(string json) =>
        JsonSerializer.Deserialize<FormCatalogPresentationExample[]>(json, JsonSerializerOptions.Web)!;

    // Default text and detail keep the .NET whitespace fallback and measure UTF-16 code units.
    private const string DefaultPresentationCheckSql = """
        WITH cultures AS (
            SELECT culture FROM unnest({1}::text[]) AS requested(culture)
        ), localized AS (
            SELECT item."Id", item."Position", cultures.culture,
                CASE WHEN cultures.culture = 'en' THEN COALESCE(value.text_en, value.text_es)
                    ELSE COALESCE(value.text_es, value.text_en) END AS title,
                CASE WHEN cultures.culture = 'en' THEN COALESCE(value.detail_en, value.detail_es)
                    ELSE COALESCE(value.detail_es, value.detail_en) END AS description
            FROM "BusinessFormCatalogItems" AS item
            CROSS JOIN cultures
            CROSS JOIN LATERAL (
                SELECT CASE WHEN item."TextEs" ~ spaces.nonblank THEN item."TextEs" END AS text_es,
                    CASE WHEN item."TextEn" ~ spaces.nonblank THEN item."TextEn" END AS text_en,
                    CASE WHEN item."DetailEs" ~ spaces.nonblank THEN item."DetailEs" END AS detail_es,
                    CASE WHEN item."DetailEn" ~ spaces.nonblank THEN item."DetailEn" END AS detail_en
                FROM (VALUES (U&'[^\0009-\000D\0020\0085\00A0\1680\2000-\200A\2028\2029\202F\205F\3000]')) AS spaces(nonblank)
            ) AS value
            WHERE item."CatalogId" = {0} AND item."IsActive"
        ), failures AS (
            SELECT culture, "Id", "Position", title, too_long.kind,
                row_number() OVER (PARTITION BY culture, too_long.kind ORDER BY "Position", "Id") AS position
            FROM localized
            CROSS JOIN LATERAL (VALUES
                ('title', title, {2}::integer),
                ('description', description, {3}::integer)
            ) AS too_long(kind, text, limit_length)
            WHERE length(too_long.text) + length(regexp_replace(too_long.text COLLATE "C", U&'[^\+010000-\+10FFFF]', '', 'g'))
                > too_long.limit_length
        )
        SELECT cultures.culture AS "Culture",
            count(failures.kind) FILTER (WHERE kind = 'title')::integer AS "TitleCount",
            count(failures.kind) FILTER (WHERE kind = 'description')::integer AS "DescriptionCount",
            COALESCE(jsonb_agg(jsonb_build_object('itemId', "Id", 'title', COALESCE(title, '')) ORDER BY position)
                FILTER (WHERE kind = 'title' AND position <= 3), '[]'::jsonb)::text AS "TitleExamplesJson",
            COALESCE(jsonb_agg(jsonb_build_object('itemId', "Id", 'title', COALESCE(title, '')) ORDER BY position)
                FILTER (WHERE kind = 'description' AND position <= 3), '[]'::jsonb)::text AS "DescriptionExamplesJson"
        FROM cultures LEFT JOIN failures ON failures.culture = cultures.culture
        GROUP BY cultures.culture
        """;

    private sealed record FieldValueCount(Guid FieldId, int Count);
    private sealed record DefaultCheckRow(string Culture, int TitleCount, int DescriptionCount, string TitleExamplesJson,
        string DescriptionExamplesJson);
}
