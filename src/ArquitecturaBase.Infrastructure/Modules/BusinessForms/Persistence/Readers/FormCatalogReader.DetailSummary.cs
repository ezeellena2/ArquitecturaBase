using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal sealed partial class FormCatalogReader
{
    // AB-359: the key carries everything the summary is read from, so an entry never goes stale; the lifetime only bounds the keys
    // that a later save leaves behind.
    private static readonly TimeSpan SummaryLifetime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan SummaryWarningWindow = TimeSpan.FromMinutes(1);
    private static long lastSummaryWarning;
    private byte[]? summaryKey;

    // AB-359: the counts by field and the presentation check go over every active option, so outside a transaction they are read
    // once per state, by whoever saves the catalog first (the receipt of a save reads it after the commit) or by the first detail
    // after a change, and the rest of the reads come from Redis. Inside a transaction, or with Redis down, they come from PostgreSQL.
    public async Task<FormCatalogDetailSummaryRow> FindDetailSummaryAsync(Guid catalogId, FormCatalogSummaryReadRequest request,
        CancellationToken cancellationToken)
    {
        var query = SummaryQuery.From(catalogId, request);
        if (cache is not null && hashing is not null && dbContext.Database.CurrentTransaction is null
            && await FindSummaryKeyAsync(query, hashing.Value.HashKey, cancellationToken) is { } key)
        {
            try
            {
                return Summary(request, await cache.GetOrCreateInOwnScopeAsync<ApplicationDbContext, SummaryQuery, PresentationCheckRow[]>(
                    key, query, static (db, state, token) => ReadChecksAsync(db, state, token), SummaryLifetime, cancellationToken));
            }
            catch (Exception exception) when (RedisCache.IsUnavailable(exception))
            {
                cancellationToken.ThrowIfCancellationRequested();
                LogSummaryFromDatabase(exception);
            }
        }

        return Summary(request, await ReadChecksAsync(dbContext, query, cancellationToken));
    }

    // The revisions of the catalog and of the sources its presentation takes texts from (a save, an import, a feed or a new issued
    // option advances them), plus everything else the SQL reads: the languages with their texts and separators, the limits and the
    // parts, under an HMAC of the installation (CacheBoundaryTests). A catalog that no longer exists is not cached.
    private async Task<RedisCacheKey?> FindSummaryKeyAsync(SummaryQuery query, string settingsKey, CancellationToken cancellationToken)
    {
        var ids = query.SourceIds.Append(query.CatalogId).ToArray();
        var revisions = (await dbContext.Set<BusinessFormCatalog>().AsNoTracking().Where(catalog => ids.Contains(catalog.Id))
            .Select(catalog => new { catalog.Id, catalog.Revision }).ToListAsync(cancellationToken)).OrderBy(row => row.Id).ToArray();
        if (revisions.SingleOrDefault(row => row.Id == query.CatalogId) is not { } catalog) return null;
        var stamp = string.Join(';', revisions.Select(row => string.Create(CultureInfo.InvariantCulture, $"{row.Id:N}={row.Revision}")));
        summaryKey ??= DeriveSummaryKey(settingsKey);
        var hash = Convert.ToHexStringLower(HMACSHA256.HashData(summaryKey, Encoding.UTF8.GetBytes(stamp + "\n" + query.Fingerprint)));
        return new RedisCacheKey(string.Create(CultureInfo.InvariantCulture,
            $"form-catalog-summary:{query.CatalogId:N}:{catalog.Revision}:{hash}:v1"));
    }

    private static byte[] DeriveSummaryKey(string settingsKey)
    {
        var secret = Convert.FromBase64String(settingsKey);
        try
        {
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, info: "form-catalog-summary-key-v1"u8.ToArray());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    private static async Task<PresentationCheckRow[]> ReadChecksAsync(ApplicationDbContext db, SummaryQuery query,
        CancellationToken cancellationToken)
    {
        var rows = query.Parts is not { } parts
            ? db.Database.SqlQueryRaw<PresentationCheckRow>(DefaultPresentationCheckSql, query.CatalogId, query.Cultures, query.FieldIds,
                BusinessFormCatalogItem.MaxTextLength, BusinessFormCatalogItem.MaxDetailLength)
            : db.Database.SqlQueryRaw<PresentationCheckRow>(CustomPresentationCheckSql, query.CatalogId, query.Cultures, query.FieldIds,
                BusinessFormCatalogItem.MaxTextLength, BusinessFormCatalogItem.MaxDetailLength, parts, query.Separator);
        return await rows.ToArrayAsync(cancellationToken);
    }

    private static FormCatalogDetailSummaryRow Summary(FormCatalogSummaryReadRequest request, PresentationCheckRow[] checks)
    {
        var counts = checks.Length == 0 ? new Dictionary<Guid, int>()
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

    // A Warning once a minute per process, the rest in Debug.
    private void LogSummaryFromDatabase(Exception exception)
    {
        var activeLogger = logger ?? NullLogger<FormCatalogReader>.Instance;
        var now = Stopwatch.GetTimestamp();
        var previous = Interlocked.Read(ref lastSummaryWarning);
        if ((previous == 0 || Stopwatch.GetElapsedTime(previous, now) >= SummaryWarningWindow)
            && Interlocked.CompareExchange(ref lastSummaryWarning, now, previous) == previous)
        {
            SummaryFromDatabase(activeLogger, exception);
        }
        else
        {
            SummaryFromDatabaseAgain(activeLogger);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis did not respond: the summary of a catalog was read from the database.")]
    private static partial void SummaryFromDatabase(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "Redis did not respond again: the summary of a catalog was read from the database; the Warning comes once a minute.")]
    private static partial void SummaryFromDatabaseAgain(ILogger logger);

    // What the SQL reads besides the rows, for a factory that runs in its own scope without anything of the caller.
    internal sealed record SummaryQuery(Guid CatalogId, string Cultures, string[] FieldIds, string? Parts, string Separator, Guid[] SourceIds)
    {
        public static SummaryQuery From(Guid catalogId, FormCatalogSummaryReadRequest request) => new(catalogId,
            JsonSerializer.Serialize(request.Cultures, JsonSerializerOptions.Web),
            [.. request.FieldIds.Select(id => id.ToString("D"))],
            request.Parts is null ? null : JsonSerializer.Serialize(request.Parts, JsonSerializerOptions.Web),
            request.Separator,
            [.. (request.Parts ?? []).Where(part => part.Type == "catalog").Select(part => part.SourceCatalogId).OfType<Guid>().Distinct()]);

        public string Fingerprint => string.Join('\n', Cultures, string.Join(',', FieldIds), Parts ?? "-", Parts is null ? "-" : Separator,
            BusinessFormCatalogItem.MaxTextLength.ToString(CultureInfo.InvariantCulture),
            BusinessFormCatalogItem.MaxDetailLength.ToString(CultureInfo.InvariantCulture));
    }

    // Localized pieces keep the .NET whitespace fallback and measure UTF-16 code units, without regular expressions (R3): a piece
    // has content when trimming the whitespace of .NET (char.IsWhiteSpace) leaves something.
    private static string PresentationCheckSql(string localized) => $$"""
        WITH cultures AS (
            SELECT * FROM jsonb_to_recordset({1}::jsonb)
                AS language(culture text, "numberGroupSeparator" text, "numberDecimalSeparator" text, yes text, no text)
        ), spaces AS (
            SELECT U&'\0009\000A\000B\000C\000D\0020\0085\00A0\1680\2000\2001\2002\2003\2004\2005\2006\2007\2008\2009\200A\2028\2029\202F\205F\3000' AS blank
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

    // PostgreSQL text excludes NUL and unpaired surrogates, so a character above U+FFFF is the only one that takes two UTF-16 units.
    // The composed title is null when every piece is blank.
    private static string TooLongSql(string value, string limit) => $$"""
        CASE
            WHEN {{value}} IS NULL THEN false
            WHEN length({{value}}) > {{limit}}::integer THEN true
            WHEN octet_length({{value}}) <= {{limit}}::integer THEN false
            ELSE length({{value}}) + (SELECT count(*) FROM unnest(string_to_array({{value}}, NULL)) AS piece(part)
                WHERE ascii(piece.part) > 65535) > {{limit}}::integer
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
            SELECT CASE WHEN btrim(item."TextEs", spaces.blank) <> '' THEN item."TextEs" END AS text_es,
                CASE WHEN btrim(item."TextEn", spaces.blank) <> '' THEN item."TextEn" END AS text_en,
                CASE WHEN btrim(item."DetailEs", spaces.blank) <> '' THEN item."DetailEs" END AS detail_es,
                CASE WHEN btrim(item."DetailEn", spaces.blank) <> '' THEN item."DetailEn" END AS detail_en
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
                SELECT CASE WHEN btrim(source."TextEs", spaces.blank) <> '' THEN source."TextEs" END AS text_es,
                    CASE WHEN btrim(source."TextEn", spaces.blank) <> '' THEN source."TextEn" END AS text_en,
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
            WHERE btrim(formatted.value, spaces.blank) <> ''
        ) AS shown
        """;

    private static readonly string DefaultPresentationCheckSql = PresentationCheckSql(DefaultPresentationSql);
    private static readonly string CustomPresentationCheckSql = PresentationCheckSql(CustomPresentationSql);

    internal sealed record PresentationCheckRow(string Culture, int TitleCount, int DescriptionCount, string TitleExamplesJson,
        string DescriptionExamplesJson, bool InvalidPresentation, string FieldValuesJson);
}
