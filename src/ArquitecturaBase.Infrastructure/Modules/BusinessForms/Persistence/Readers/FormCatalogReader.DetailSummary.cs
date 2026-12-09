using System.Text.Json;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal sealed partial class FormCatalogReader
{
    public async Task<FormCatalogDetailSummaryRow> FindDetailSummaryAsync(Guid catalogId, FormCatalogSummaryReadRequest request,
        CancellationToken cancellationToken)
    {
        var fieldIds = request.FieldIds.Select(id => id.ToString("D")).ToArray();
        var cultures = JsonSerializer.Serialize(request.Cultures, JsonSerializerOptions.Web);
        var query = request.Parts is null
            ? dbContext.Database.SqlQueryRaw<PresentationCheckRow>(DefaultPresentationCheckSql, catalogId, cultures, fieldIds,
                BusinessFormCatalogItem.MaxTextLength, BusinessFormCatalogItem.MaxDetailLength)
            : dbContext.Database.SqlQueryRaw<PresentationCheckRow>(CustomPresentationCheckSql, catalogId, cultures, fieldIds,
                BusinessFormCatalogItem.MaxTextLength, BusinessFormCatalogItem.MaxDetailLength,
                JsonSerializer.Serialize(request.Parts, JsonSerializerOptions.Web), request.Separator);
        var checks = await query.ToListAsync(cancellationToken);
        var counts = checks.Count == 0 ? new Dictionary<Guid, int>()
            : JsonSerializer.Deserialize<Dictionary<Guid, int>>(checks[0].FieldValuesJson, JsonSerializerOptions.Web)!;
        return new(counts, new(request.Cultures.Select(language =>
        {
            var check = checks.Single(value => value.Culture == language.Culture);
            return new FormCatalogPresentationCultureCheckResponse(language.Culture, check.TitleCount, Examples(check.TitleExamplesJson),
                check.DescriptionCount, Examples(check.DescriptionExamplesJson));
        }).ToArray()))
        {
            InvalidPresentationCultures = checks.Where(check => check.InvalidPresentation).Select(check => check.Culture).ToArray(),
        };
    }

    private static FormCatalogPresentationExample[] Examples(string json) =>
        JsonSerializer.Deserialize<FormCatalogPresentationExample[]>(json, JsonSerializerOptions.Web)!;

    // Localized pieces keep the .NET whitespace fallback and measure UTF-16 code units.
    private static string PresentationCheckSql(string localized) => $$"""
        WITH cultures AS (
            SELECT * FROM jsonb_to_recordset({1}::jsonb)
                AS language(culture text, "numberGroupSeparator" text, "numberDecimalSeparator" text, yes text, no text)
        ), spaces AS (
            SELECT U&'[^\0009-\000D\0020\0085\00A0\1680\2000-\200A\2028\2029\202F\205F\3000]' AS nonblank
        ), localized AS (
            {{localized}}
        ), field_counts AS (
            SELECT key, count(*) AS count
            FROM "BusinessFormCatalogItems" AS item
            CROSS JOIN LATERAL jsonb_object_keys(item."FieldValuesJson") AS value(key)
            WHERE cardinality({2}::text[]) > 0 AND item."CatalogId" = {0} AND key = ANY({2}::text[])
            GROUP BY key
        ), classified AS MATERIALIZED (
            SELECT "Id", "Position", culture, title,
                {{TooLongSql("title", "{3}")}} AS title_too_long,
                {{TooLongSql("description", "{4}")}} AS description_too_long
            FROM localized
        ), failures AS (
            SELECT culture, "Id", "Position", title, problem.kind,
                row_number() OVER (PARTITION BY culture, problem.kind ORDER BY "Position", "Id") AS position
            FROM classified
            CROSS JOIN LATERAL (VALUES
                ('title', title_too_long),
                ('description', description_too_long),
                ('invalid', NOT title_too_long AND (title IS NULL OR description_too_long))
            ) AS problem(kind, failed)
            WHERE problem.failed
        )
        SELECT cultures.culture AS "Culture",
            count(failures.kind) FILTER (WHERE kind = 'title')::integer AS "TitleCount",
            count(failures.kind) FILTER (WHERE kind = 'description')::integer AS "DescriptionCount",
            COALESCE(jsonb_agg(jsonb_build_object('itemId', "Id", 'title', COALESCE(title, '')) ORDER BY position)
                FILTER (WHERE kind = 'title' AND position <= 3), '[]'::jsonb)::text AS "TitleExamplesJson",
            COALESCE(jsonb_agg(jsonb_build_object('itemId', "Id", 'title', COALESCE(title, '')) ORDER BY position)
                FILTER (WHERE kind = 'description' AND position <= 3), '[]'::jsonb)::text AS "DescriptionExamplesJson",
            count(*) FILTER (WHERE kind = 'invalid') > 0 AS "InvalidPresentation",
            (SELECT COALESCE(jsonb_object_agg(key, count), jsonb_build_object())::text FROM field_counts) AS "FieldValuesJson"
        FROM cultures LEFT JOIN failures ON failures.culture = cultures.culture
        GROUP BY cultures.culture
        """;

    // PostgreSQL text excludes NUL and unpaired surrogates. The composed title is null when every piece is blank.
    private static string TooLongSql(string value, string limit) => $$"""
        CASE
            WHEN {{value}} IS NULL THEN false
            WHEN length({{value}}) > {{limit}}::integer THEN true
            WHEN octet_length({{value}}) <= {{limit}}::integer THEN false
            ELSE 2 * length({{value}}) - length(regexp_replace({{value}} COLLATE "C", U&'[\+010000-\+10FFFF]', '', 'g'))
                > {{limit}}::integer
        END
        """;

    private const string LocalizedItemsSql = """
        SELECT item.*, cultures.*,
            CASE WHEN cultures.culture = 'en' THEN COALESCE(value.text_en, value.text_es)
                ELSE COALESCE(value.text_es, value.text_en) END AS text,
            CASE WHEN cultures.culture = 'en' THEN COALESCE(value.detail_en, value.detail_es)
                ELSE COALESCE(value.detail_es, value.detail_en) END AS detail
        FROM "BusinessFormCatalogItems" AS item
        CROSS JOIN cultures
        CROSS JOIN spaces
        CROSS JOIN LATERAL (
            SELECT CASE WHEN item."TextEs" ~ spaces.nonblank THEN item."TextEs" END AS text_es,
                CASE WHEN item."TextEn" ~ spaces.nonblank THEN item."TextEn" END AS text_en,
                CASE WHEN item."DetailEs" ~ spaces.nonblank THEN item."DetailEs" END AS detail_es,
                CASE WHEN item."DetailEn" ~ spaces.nonblank THEN item."DetailEn" END AS detail_en
        ) AS value
        WHERE item."CatalogId" = {0} AND item."IsActive"
        """;

    private static readonly string DefaultPresentationSql = $$"""
        SELECT "Id", "Position", culture, text AS title, detail AS description
        FROM ({{LocalizedItemsSql}}) AS item
        """;

    // Scalar values have already been validated and canonicalized by the catalog writer. Only a declared source can supply a label.
    private static readonly string CustomPresentationSql = $$"""
        WITH parts AS MATERIALIZED (
            SELECT *
            FROM jsonb_to_recordset({5}::jsonb) AS part(kind text, position integer, key text, type text, "sourceCatalogId" uuid)
        )
        SELECT item."Id", item."Position", item.culture, shown.title, shown.description
        FROM ({{LocalizedItemsSql}}) AS item
        CROSS JOIN spaces
        CROSS JOIN LATERAL (
            SELECT string_agg(formatted.value, {6} ORDER BY part.position) FILTER (WHERE part.kind = 'title') AS title,
                string_agg(formatted.value, {6} ORDER BY part.position) FILTER (WHERE part.kind = 'description') AS description
            FROM parts AS part
            CROSS JOIN LATERAL (
                SELECT CASE part.key
                    WHEN 'text' THEN item.text WHEN 'detail' THEN item.detail WHEN 'code' THEN item."Code" WHEN 'value' THEN item."Value"
                    ELSE item."FieldValuesJson" ->> part.key END AS value
            ) AS raw
            LEFT JOIN "BusinessFormCatalogItems" AS source ON source."CatalogId" = part."sourceCatalogId"
                AND source."Id" = CASE WHEN part.type = 'catalog' AND pg_input_is_valid(raw.value, 'uuid') THEN raw.value::uuid END
            CROSS JOIN LATERAL (
                SELECT CASE WHEN source."TextEs" ~ spaces.nonblank THEN source."TextEs" END AS text_es,
                    CASE WHEN source."TextEn" ~ spaces.nonblank THEN source."TextEn" END AS text_en,
                    CASE WHEN part.type IN ('integer', 'decimal') THEN trim_scale(raw.value::numeric)::text END AS number
            ) AS display
            CROSS JOIN LATERAL (
                SELECT CASE part.type
                    WHEN 'catalog' THEN CASE WHEN item.culture = 'en' THEN COALESCE(display.text_en, display.text_es)
                        ELSE COALESCE(display.text_es, display.text_en) END
                    WHEN 'boolean' THEN CASE WHEN raw.value IS NULL THEN NULL WHEN raw.value = 'true' THEN item.yes ELSE item.no END
                    WHEN 'date' THEN CASE WHEN item.culture = 'en'
                        THEN substring(raw.value, 6, 2) || '/' || substring(raw.value, 9, 2) || '/' || substring(raw.value, 1, 4)
                        ELSE substring(raw.value, 9, 2) || '/' || substring(raw.value, 6, 2) || '/' || substring(raw.value, 1, 4) END
                    WHEN 'integer' THEN replace(to_char(display.number::numeric, 'FM999,999,999,999,999,999,999,999,999,999,990'),
                        ',', item."numberGroupSeparator")
                    WHEN 'decimal' THEN CASE WHEN left(display.number, 1) = '-' THEN '-' ELSE '' END
                        || replace(to_char(abs(split_part(display.number, '.', 1)::numeric),
                            'FM999,999,999,999,999,999,999,999,999,999,990'), ',', item."numberGroupSeparator")
                        || COALESCE(item."numberDecimalSeparator" || NULLIF(split_part(display.number, '.', 2), ''), '')
                    ELSE raw.value END AS value
            ) AS formatted
            WHERE formatted.value ~ spaces.nonblank
        ) AS shown
        """;

    private static readonly string DefaultPresentationCheckSql = PresentationCheckSql(DefaultPresentationSql);
    private static readonly string CustomPresentationCheckSql = PresentationCheckSql(CustomPresentationSql);

    private sealed record PresentationCheckRow(string Culture, int TitleCount, int DescriptionCount, string TitleExamplesJson,
        string DescriptionExamplesJson, bool InvalidPresentation, string FieldValuesJson);
}
