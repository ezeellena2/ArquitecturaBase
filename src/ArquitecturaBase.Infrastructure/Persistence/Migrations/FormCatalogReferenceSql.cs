namespace ArquitecturaBase.Infrastructure.Persistence.Migrations;

// The same source queries maintain the index on write and populate databases that predate it.
internal static class FormCatalogReferenceSql
{
    // The migration must keep compiling when the optional module and its enum are removed.
    private enum SourceKind : short
    {
        FormDraft = 1,
        FormVersion = 2,
        RuleSet = 3,
        SuggestionSet = 4,
        CatalogField = 5,
        CatalogItemValue = 6,
        PersonAttribute = 7,
        PersonData = 8,
        FormRecord = 9,
        FormRecordReference = 10,
        FormRecordCatalogField = 11,
        FormRecordValue = 12,
    }

    private sealed record Source(SourceKind Kind, string Table, string Columns, string Payload,
        string DefinitionId = "NULL::uuid", string SubjectId = "NULL::uuid");

    private static readonly Source[] Sources =
    [
        new(SourceKind.FormDraft, "FormDefinitions", """ "SchemaJson", "DocumentReadingJson", "ProposalEvidenceJson", "IsDeleted" """,
            """ jsonb_build_array(source."SchemaJson", source."DocumentReadingJson", source."ProposalEvidenceJson") """),
        new(SourceKind.FormVersion, "BusinessFormVersions", """ "SchemaJson", "DocumentReadingJson" """,
            """ jsonb_build_array(source."SchemaJson", source."DocumentReadingJson") """, """ source."DefinitionId" """),
        new(SourceKind.RuleSet, "BusinessFormRuleSets", """ "RulesJson", "QuestionSchemaJson" """,
            """ jsonb_build_array(source."RulesJson", source."QuestionSchemaJson") """, """ source."DefinitionId" """),
        new(SourceKind.SuggestionSet, "BusinessFormSuggestions", """ "SuggestionsJson" """,
            """ source."SuggestionsJson" """, """ source."DefinitionId" """),
        new(SourceKind.CatalogField, "BusinessFormCatalogs", """ "FieldsJson" """, """ source."FieldsJson" """),
        new(SourceKind.CatalogItemValue, "BusinessFormCatalogItems", """ "FieldValuesJson" """,
            """ source."FieldValuesJson" """, """ source."CatalogId" """),
        new(SourceKind.PersonAttribute, "BusinessFormPersonAttributes", """ "SourceCatalogId" """,
            """ to_jsonb(source."SourceCatalogId") """),
        new(SourceKind.PersonData, "BusinessFormPersonData", """ "ValuesJson" """, """ source."ValuesJson" """),
        new(SourceKind.FormRecord, "BusinessFormRecords", """ "ValuesJson", "CaptureOriginJson" """,
            """ jsonb_build_array(source."ValuesJson", source."CaptureOriginJson") """, """ source."DefinitionId" """, """ source."Id" """),
        new(SourceKind.FormRecordReference, "BusinessFormRecordReferences", """ "CatalogId", "ItemId", "FieldValuesJson" """,
            """ jsonb_build_array(source."CatalogId", source."ItemId", source."FieldValuesJson") """, """ source."DefinitionId" """, """ source."RecordId" """),
        new(SourceKind.FormRecordCatalogField, "BusinessFormRecordCatalogFields", """ "CatalogId", "DefinitionId", "RecordNumber" """,
            """ to_jsonb(source."CatalogId") """, """ source."DefinitionId" """,
            """
            COALESCE((
                SELECT r."Id" FROM "BusinessFormRecords" AS r
                WHERE r."DefinitionId" = source."DefinitionId" AND r."Number" = source."RecordNumber"
                ORDER BY r."CreatedAtUtc", r."Id"
                LIMIT 1
            ), source."Id")
            """),
        new(SourceKind.FormRecordValue, "BusinessFormRecordValues", """ "ChoiceId", "TextValue" """,
            """ jsonb_build_array(source."ChoiceId", source."TextValue") """, """ source."DefinitionId" """, """ source."RecordId" """),
    ];

    public static string Up => Functions + string.Join(Environment.NewLine, Sources.Select(CreateRecorder)) + IdentityTriggers;

    public static string Down =>
        IdentityTriggerDrops + string.Join(Environment.NewLine, Sources.Select(DropRecorder)) + """
        DROP FUNCTION forms_catalog_identities(jsonb);
        DROP FUNCTION forms_catalog_uuid(text);
        DROP TABLE "BusinessFormCatalogReferenceBackfill";
        """;

    public static string Backfill => """
        DO $backfill$
        BEGIN
            IF EXISTS (SELECT 1 FROM "BusinessFormCatalogReferenceBackfill") THEN
                RETURN;
            END IF;
        """ + Environment.NewLine +
        "LOCK TABLE " + string.Join(", ", Sources.Select(source => $"\"{source.Table}\"")) + " IN SHARE MODE;" + Environment.NewLine +
        """
            INSERT INTO "BusinessFormCatalogReferences" ("Id", "CatalogId", "TargetKind", "TargetId", "ReferenceId", "CountsAsActiveUsage")
            SELECT uuidv7(), catalog."Id", 0, catalog."Id", f.id, false
            FROM "BusinessFormCatalogs" AS catalog
            CROSS JOIN LATERAL forms_catalog_identities(catalog."FieldsJson") AS f(id)
            ON CONFLICT DO NOTHING;
        """ + Environment.NewLine + string.Join(Environment.NewLine, Sources.Select(source => Insert(source, $""" "{source.Table}" AS source """))) +
        """

            INSERT INTO "BusinessFormCatalogReferenceBackfill" ("Id") VALUES (1) ON CONFLICT DO NOTHING;
        END
        $backfill$;
        """;

    private const string Functions = """
        CREATE TABLE "BusinessFormCatalogReferenceBackfill" ("Id" integer PRIMARY KEY);

        CREATE FUNCTION forms_catalog_uuid(value text) RETURNS uuid
        LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $fn$
            SELECT CASE WHEN value ~ '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$'
                THEN value::uuid END
        $fn$;

        CREATE FUNCTION forms_catalog_identities(fields jsonb) RETURNS SETOF uuid
        LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $fn$
            SELECT DISTINCT forms_catalog_uuid(field ->> 'id') FROM jsonb_array_elements(fields) AS field
            WHERE forms_catalog_uuid(field ->> 'id') IS NOT NULL
        $fn$;

        """;

    private static string FunctionName(Source source) => "forms_catalog_record_" + (short)source.Kind;

    private static string CreateRecorder(Source source) => $$"""
        CREATE FUNCTION {{FunctionName(source)}}() RETURNS trigger LANGUAGE plpgsql AS $fn$
        BEGIN
            IF TG_OP <> 'INSERT' THEN
                DELETE FROM "BusinessFormCatalogReferences" WHERE "TargetKind" = {{(short)source.Kind}} AND "TargetId" = OLD."Id";
            END IF;
            IF TG_OP <> 'DELETE' THEN
                {{Insert(source, "(SELECT NEW.*) AS source")}}
            END IF;
            RETURN NULL;
        END
        $fn$;

        CREATE CONSTRAINT TRIGGER {{FunctionName(source)}} AFTER INSERT OR UPDATE OF {{source.Columns}} OR DELETE ON "{{source.Table}}"
            DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION {{FunctionName(source)}}();

        """;

    private static string DropRecorder(Source source) => $"""
        DROP TRIGGER {FunctionName(source)} ON "{source.Table}";
        DROP FUNCTION {FunctionName(source)}();

        """;

    private static string Insert(Source source, string from)
    {
        var (rawIds, active, subject) = source.Kind switch
        {
            SourceKind.CatalogField => ($"""
                SELECT forms_catalog_uuid(field ->> 'sourceCatalogId') AS id, forms_catalog_uuid(field ->> 'id') AS subject
                FROM jsonb_array_elements({source.Payload}) AS field
                """, "false", "ref.subject"),
            SourceKind.PersonData => ($"""
                SELECT forms_catalog_uuid(kv.value) AS id, forms_catalog_uuid(kv.key) AS subject
                FROM jsonb_each_text({source.Payload}) AS kv
                """, "false", "ref.subject"),
            SourceKind.FormDraft => QuestionIds(source, "fields", """ NOT source."IsDeleted" """),
            SourceKind.FormVersion => QuestionIds(source, "questions", """
                EXISTS (
                    SELECT 1 FROM "FormDefinitions" AS d
                    WHERE d."Id" = source."DefinitionId" AND NOT d."IsDeleted" AND d."ActiveVersionId" = source."Id"
                )
                """),
            _ => (JsonIds(source, source.Kind == SourceKind.CatalogItemValue ? "$.*" : "$.**"),
                "false", source.SubjectId),
        };
        var catalogOnly = source.Kind is SourceKind.CatalogField
            or SourceKind.PersonAttribute or SourceKind.FormRecordCatalogField;
        var excludedCatalog = source.Kind switch
        {
            SourceKind.CatalogField => """ AND catalog."Id" <> source."Id" """,
            SourceKind.CatalogItemValue => """ AND (catalog."Id" <> source."CatalogId" OR ref.id <> catalog."Id") """,
            _ => "",
        };
        var otherIdentities = catalogOnly ? "" : """
            UNION ALL
            SELECT item."CatalogId", NULL::uuid FROM "BusinessFormCatalogItems" AS item WHERE item."Id" = ref.id
            UNION ALL
            SELECT field."CatalogId", field."ReferenceId" FROM "BusinessFormCatalogReferences" AS field
            WHERE field."TargetKind" = 0 AND field."ReferenceId" = ref.id
            """;
        return $$"""
            INSERT INTO "BusinessFormCatalogReferences"
                ("Id", "CatalogId", "TargetKind", "TargetId", "SubTargetId", "CatalogFieldId", "ReferenceId", "SubjectId", "CountsAsActiveUsage")
            SELECT uuidv7(), catalog."Id", {{(short)source.Kind}}, source."Id", {{source.DefinitionId}}, owner.field_id, ref.id, {{subject}}, {{active}}
            FROM {{from}}
            CROSS JOIN LATERAL ({{rawIds}}) AS ref
            CROSS JOIN LATERAL (
                SELECT ref.id AS catalog_id, NULL::uuid AS field_id
                {{otherIdentities}}
            ) AS owner
            CROSS JOIN LATERAL (
                SELECT c."Id" FROM "BusinessFormCatalogs" AS c WHERE c."Id" = owner.catalog_id FOR KEY SHARE
            ) AS catalog
            WHERE ref.id IS NOT NULL {{excludedCatalog}}
            ON CONFLICT DO NOTHING;
            """;
    }

    private static (string Ids, string Active, string Subject) QuestionIds(Source source, string array, string isActive) =>
        ($"""
            SELECT raw.id, false AS direct FROM ({JsonIds(source, "$.**")}) AS raw
            UNION ALL
            SELECT DISTINCT forms_catalog_uuid(question #>> ARRAY['source', 'catalog']), true
            FROM jsonb_array_elements(source."SchemaJson" -> '{array}') AS question
            """, $""" ref.direct AND owner.catalog_id = ref.id AND ({isActive}) """,
            """ CASE WHEN ref.direct AND owner.catalog_id = ref.id THEN ref.id END """);

    private static string JsonIds(Source source, string path) => $$"""
        SELECT DISTINCT forms_catalog_uuid(value #>> ARRAY[]::text[]) AS id
        FROM jsonb_path_query({{source.Payload}}, '{{path}} ? (@.type() == "string")') AS value
        WHERE forms_catalog_uuid(value #>> ARRAY[]::text[]) IS NOT NULL
        """;

    private const string IdentityTriggers = """

        CREATE FUNCTION forms_catalog_field_identity() RETURNS trigger LANGUAGE plpgsql AS $fn$
        BEGIN
            IF TG_OP <> 'INSERT' THEN
                DELETE FROM "BusinessFormCatalogReferences" AS ref
                WHERE ref."CatalogId" = OLD."Id"
                  AND ref."ReferenceId" IN (
                    SELECT id FROM forms_catalog_identities(OLD."FieldsJson") AS old_field(id)
                    EXCEPT SELECT id FROM forms_catalog_identities(CASE WHEN TG_OP = 'DELETE' THEN NULL ELSE NEW."FieldsJson" END) AS new_field(id)
                  );
            END IF;
            IF TG_OP <> 'DELETE' THEN
                INSERT INTO "BusinessFormCatalogReferences"
                    ("Id", "CatalogId", "TargetKind", "TargetId", "ReferenceId", "CountsAsActiveUsage")
                SELECT uuidv7(), NEW."Id", 0, NEW."Id", f.id, false
                FROM forms_catalog_identities(NEW."FieldsJson") AS f(id)
                ON CONFLICT DO NOTHING;
                RETURN NEW;
            END IF;
            RETURN OLD;
        END
        $fn$;

        CREATE TRIGGER forms_catalog_store_field_identity AFTER INSERT OR UPDATE OF "FieldsJson" ON "BusinessFormCatalogs"
            FOR EACH ROW EXECUTE FUNCTION forms_catalog_field_identity();
        CREATE TRIGGER forms_catalog_remove_field_identity BEFORE DELETE ON "BusinessFormCatalogs"
            FOR EACH ROW EXECUTE FUNCTION forms_catalog_field_identity();

        CREATE FUNCTION forms_catalog_remove_item_identity() RETURNS trigger LANGUAGE plpgsql AS $fn$
        BEGIN
            DELETE FROM "BusinessFormCatalogReferences" AS ref WHERE ref."CatalogId" = OLD."CatalogId" AND ref."ReferenceId" = OLD."Id";
            RETURN OLD;
        END
        $fn$;

        CREATE TRIGGER forms_catalog_remove_item_identity BEFORE DELETE ON "BusinessFormCatalogItems"
            FOR EACH ROW EXECUTE FUNCTION forms_catalog_remove_item_identity();

        CREATE FUNCTION forms_catalog_refresh_active_version() RETURNS trigger LANGUAGE plpgsql AS $fn$
        BEGIN
            UPDATE "BusinessFormCatalogReferences"
            SET "CountsAsActiveUsage" = false
            WHERE "TargetKind" = 2 AND "TargetId" = OLD."ActiveVersionId" AND "CountsAsActiveUsage";

            IF NOT NEW."IsDeleted" THEN
                UPDATE "BusinessFormCatalogReferences"
                SET "CountsAsActiveUsage" = true
                WHERE "TargetKind" = 2 AND "TargetId" = NEW."ActiveVersionId" AND "SubjectId" IS NOT NULL;
            END IF;
            RETURN NULL;
        END
        $fn$;

        CREATE TRIGGER forms_catalog_refresh_active_version AFTER UPDATE OF "ActiveVersionId", "IsDeleted" ON "FormDefinitions"
            FOR EACH ROW WHEN (OLD."ActiveVersionId" IS DISTINCT FROM NEW."ActiveVersionId" OR OLD."IsDeleted" IS DISTINCT FROM NEW."IsDeleted")
            EXECUTE FUNCTION forms_catalog_refresh_active_version();
        """;

    private const string IdentityTriggerDrops = """
        DROP TRIGGER forms_catalog_refresh_active_version ON "FormDefinitions";
        DROP TRIGGER forms_catalog_remove_item_identity ON "BusinessFormCatalogItems";
        DROP TRIGGER forms_catalog_store_field_identity ON "BusinessFormCatalogs";
        DROP TRIGGER forms_catalog_remove_field_identity ON "BusinessFormCatalogs";
        DROP FUNCTION forms_catalog_refresh_active_version();
        DROP FUNCTION forms_catalog_remove_item_identity();
        DROP FUNCTION forms_catalog_field_identity();

        """;
}
