namespace ArquitecturaBase.Infrastructure.Persistence.Migrations;

// A5: how many responses of each form hold each catalog, kept by statement triggers on the reference index, so the uses of a
// catalog never read the references its responses leave. A response is a distinct SubjectId of the response kinds (9 to 12),
// as the uses counted it before: it is counted when its first reference to the catalog arrives and uncounted when its last one
// goes. Its writers hold the form's lock until they commit, so two of them never count the same row of a form at once.
internal static class FormCatalogResponseCountSql
{
    public const string Up = """
        CREATE TABLE "BusinessFormCatalogResponseCounts" (
            "CatalogId" uuid NOT NULL,
            "DefinitionId" uuid NOT NULL,
            "Responses" integer NOT NULL,
            CONSTRAINT "PK_BusinessFormCatalogResponseCounts" PRIMARY KEY ("CatalogId", "DefinitionId")
        );

        CREATE INDEX "IX_BusinessFormCatalogReferences_Responses" ON "BusinessFormCatalogReferences" ("CatalogId", "SubjectId")
            WHERE "TargetKind" BETWEEN 9 AND 12;

        CREATE FUNCTION forms_catalog_count_added_responses() RETURNS trigger LANGUAGE plpgsql AS $fn$
        BEGIN
            INSERT INTO "BusinessFormCatalogResponseCounts" AS counts ("CatalogId", "DefinitionId", "Responses")
            SELECT subject."CatalogId", subject."DefinitionId", COUNT(*)::integer
            FROM (
                SELECT added."CatalogId", added."SubTargetId" AS "DefinitionId", added."SubjectId", COUNT(*) AS "Added"
                FROM added_references AS added
                WHERE added."TargetKind" BETWEEN 9 AND 12 AND added."SubTargetId" IS NOT NULL AND added."SubjectId" IS NOT NULL
                GROUP BY added."CatalogId", added."SubTargetId", added."SubjectId"
            ) AS subject
            WHERE subject."Added" = (
                SELECT COUNT(*) FROM "BusinessFormCatalogReferences" AS reference
                WHERE reference."CatalogId" = subject."CatalogId" AND reference."SubjectId" = subject."SubjectId"
                  AND reference."TargetKind" BETWEEN 9 AND 12)
            GROUP BY subject."CatalogId", subject."DefinitionId"
            ON CONFLICT ("CatalogId", "DefinitionId") DO UPDATE SET "Responses" = counts."Responses" + EXCLUDED."Responses";
            RETURN NULL;
        END
        $fn$;

        CREATE FUNCTION forms_catalog_count_removed_responses() RETURNS trigger LANGUAGE plpgsql AS $fn$
        BEGIN
            WITH gone AS (
                SELECT subject."CatalogId", subject."DefinitionId", COUNT(*)::integer AS "Responses"
                FROM (
                    SELECT DISTINCT removed."CatalogId", removed."SubTargetId" AS "DefinitionId", removed."SubjectId"
                    FROM removed_references AS removed
                    WHERE removed."TargetKind" BETWEEN 9 AND 12 AND removed."SubTargetId" IS NOT NULL AND removed."SubjectId" IS NOT NULL
                ) AS subject
                WHERE NOT EXISTS (
                    SELECT 1 FROM "BusinessFormCatalogReferences" AS reference
                    WHERE reference."CatalogId" = subject."CatalogId" AND reference."SubjectId" = subject."SubjectId"
                      AND reference."TargetKind" BETWEEN 9 AND 12)
                GROUP BY subject."CatalogId", subject."DefinitionId"
            ), emptied AS (
                DELETE FROM "BusinessFormCatalogResponseCounts" AS counts USING gone
                WHERE counts."CatalogId" = gone."CatalogId" AND counts."DefinitionId" = gone."DefinitionId"
                  AND counts."Responses" <= gone."Responses"
            )
            UPDATE "BusinessFormCatalogResponseCounts" AS counts SET "Responses" = counts."Responses" - gone."Responses"
            FROM gone
            WHERE counts."CatalogId" = gone."CatalogId" AND counts."DefinitionId" = gone."DefinitionId"
              AND counts."Responses" > gone."Responses";
            RETURN NULL;
        END
        $fn$;

        CREATE TRIGGER forms_catalog_count_added_responses AFTER INSERT ON "BusinessFormCatalogReferences"
            REFERENCING NEW TABLE AS added_references FOR EACH STATEMENT EXECUTE FUNCTION forms_catalog_count_added_responses();
        CREATE TRIGGER forms_catalog_count_removed_responses AFTER DELETE ON "BusinessFormCatalogReferences"
            REFERENCING OLD TABLE AS removed_references FOR EACH STATEMENT EXECUTE FUNCTION forms_catalog_count_removed_responses();

        """;

    // The responses the index already holds, counted under a lock that keeps its writers waiting until the triggers count them.
    public const string Backfill = """
        LOCK TABLE "BusinessFormCatalogReferences" IN SHARE ROW EXCLUSIVE MODE;
        INSERT INTO "BusinessFormCatalogResponseCounts" ("CatalogId", "DefinitionId", "Responses")
        SELECT "CatalogId", "SubTargetId", COUNT(DISTINCT "SubjectId")::integer
        FROM "BusinessFormCatalogReferences"
        WHERE "TargetKind" BETWEEN 9 AND 12 AND "SubTargetId" IS NOT NULL AND "SubjectId" IS NOT NULL
        GROUP BY "CatalogId", "SubTargetId";

        """;

    public const string Down = """
        DROP TRIGGER forms_catalog_count_removed_responses ON "BusinessFormCatalogReferences";
        DROP TRIGGER forms_catalog_count_added_responses ON "BusinessFormCatalogReferences";
        DROP FUNCTION forms_catalog_count_removed_responses();
        DROP FUNCTION forms_catalog_count_added_responses();
        DROP INDEX "IX_BusinessFormCatalogReferences_Responses";
        DROP TABLE "BusinessFormCatalogResponseCounts";

        """;
}
