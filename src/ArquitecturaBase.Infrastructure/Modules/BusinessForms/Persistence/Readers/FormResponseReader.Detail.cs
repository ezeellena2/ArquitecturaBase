using System.Text.Json;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal sealed partial class FormResponseReader
{
    public async Task<FormResponseDetailRow?> FindDetailAsync(Guid id, Guid? ownerUserId, CancellationToken cancellationToken)
    {
        var header = await FindRecordHeaderAsync(id, ownerUserId, forDetail: true, cancellationToken);
        if (header is null) return null;

        var record = await FormRecordQuery.ByCompletedReceipt(dbContext, [header.SourceReceiptId]).SingleAsync(cancellationToken);
        var versions = await records.ListVersionsAsync([record.VersionId], cancellationToken);
        var version = versions[record.VersionId];
        var collections = await FindDetailCollectionsAsync(record.RecordId, cancellationToken);
        var stored = record.WithCollections(version, ReadCollection<FormRecordReferenceRow>(collections.References),
            ReadCollection<FormRecordFileRow>(collections.Files));
        return new(header.WithRecord(stored, version), ReadCollection<FormRecordResultRow>(collections.Results),
            header.EnteredInApp, header.HasSuggestionChain);
    }

    private async Task<FormResponseRecordHeaderRow?> FindRecordHeaderAsync(Guid id, Guid? ownerUserId, bool forDetail,
        CancellationToken cancellationToken)
    {
        var header = await dbContext.Set<BusinessFormRecord>().AsNoTracking()
            .Where(value => value.Id == id && (ownerUserId == null || value.ActorUserId == ownerUserId))
            .Select(value => new FormResponseRecordHeaderRow(value.SourceReceiptId, value.SubmittedAtUtc, value.CreatedAtUtc,
                value.ActorUserId, value.State, value.CaptureOriginJson, value.OriginalReceiptId, value.ReplacesRecordId, value.ReplacedByRecordId,
                dbContext.Set<BusinessFormDocument>().Any(document => document.RecordId == value.Id),
                // An issuance that applied, also its reversal: the zone «Comprobante» keeps its place while the flow is read.
                dbContext.Set<BusinessFormActionRun>().Any(run => run.RecordId == value.Id && run.Kind == "IssueDocument"
                    && run.State != FormActionRunState.NotApplicable),
                dbContext.Users.Where(user => user.Id == value.ActorUserId).Select(user => user.DisplayName).FirstOrDefault(),
                forDetail && value.EnteredInApp,
                forDetail && (value.OriginRecordId != null || dbContext.Set<BusinessFormRecord>().Any(child => child.OriginRecordId == value.Id))))
            .SingleOrDefaultAsync(cancellationToken);

        if (header?.CaptureOriginJson is not { } originJson
            || JsonSerializer.Deserialize<FormRecordCaptureOriginSnapshot>(originJson, JsonSerializerOptions.Web)?.Origin.OperatorUserId is not { } operatorId)
            return header;

        var displayName = await dbContext.Users.AsNoTracking().Where(user => user.Id == operatorId)
            .Select(user => user.DisplayName).SingleOrDefaultAsync(cancellationToken);
        return header with { CaptureOperator = new(operatorId, displayName) };
    }

    // Aggregate each collection independently to avoid repeating its rows for each match in the other collections.
    private Task<FormResponseCollectionsJsonRow> FindDetailCollectionsAsync(Guid recordId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQuery<FormResponseCollectionsJsonRow>($"""
            SELECT
                (SELECT json_agg(reference ORDER BY reference."FieldId", reference."Row", reference."ItemId")::text
                 FROM (
                     SELECT "RecordId", "FieldId", "CatalogId", "CatalogRevision", "ItemId", "Text", "Detail", "CatalogName",
                         "TranslationsJson"::text, "Value", "ValueType", "FieldValuesJson"::text, "Row"
                     FROM "BusinessFormRecordReferences"
                     WHERE "RecordId" = {recordId}
                 ) AS reference) AS "References",
                (SELECT json_agg(file ORDER BY file."FieldId", file."Position")::text
                 FROM (
                     SELECT link."RecordId", link."FieldId", link."FileId", link."Position", stored."Name", stored."ContentType",
                         stored."Size", stored."ThumbnailKey" IS NOT NULL AS "HasThumbnail"
                     FROM "BusinessFormRecordFiles" AS link
                     JOIN "StoredFiles" AS stored ON stored."Id" = link."FileId"
                     WHERE link."RecordId" = {recordId}
                 ) AS file) AS "Files",
                (SELECT json_agg(result ORDER BY result."RecordedAtUtc", result."Id")::text
                 FROM (
                     SELECT "Id", "RecordId", "RunId", "Source", "SourceNameJson"::text, "ValuesJson"::text,
                         to_char("RecordedAtUtc" AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"Z"') AS "RecordedAtUtc"
                     FROM "BusinessFormRecordResults"
                     WHERE "RecordId" = {recordId}
                 ) AS result) AS "Results"
            """).SingleAsync(cancellationToken);

    private static T[] ReadCollection<T>(string? json) => json is null ? []
        : JsonSerializer.Deserialize<T[]>(json) ?? throw new InvalidOperationException("A response collection is invalid.");

    private sealed class FormResponseCollectionsJsonRow
    {
        public string? References { get; init; }
        public string? Files { get; init; }
        public string? Results { get; init; }
        public override string ToString() => "FormResponseCollectionsJsonRow { Content = [REDACTED] }";
    }

    private sealed record FormResponseRecordHeaderRow(Guid SourceReceiptId, DateTime SubmittedAtUtc, DateTime CreatedAtUtc,
        Guid ActorUserId, FormRecordState State, string? CaptureOriginJson, Guid? OriginalReceiptId, Guid? ReplacesRecordId,
        Guid? ReplacedByRecordId, bool HasPdf, bool HasIssuance, string? DisplayName, bool EnteredInApp, bool HasSuggestionChain)
    {
        internal FormAuthorResponse? CaptureOperator { get; init; }

        internal FormResponseStoredRow WithRecord(FormRecordStoredRow record, FormResponseVersionRow version) =>
            new(record, SubmittedAtUtc, new(ActorUserId, DisplayName), CreatedAtUtc, State.ToString(), HasPdf)
            {
                Version = version,
                HasIssuance = HasIssuance,
                CaptureOriginJson = CaptureOriginJson,
                CaptureOperator = CaptureOperator,
                OriginalReceiptId = OriginalReceiptId,
                ReplacesRecordId = ReplacesRecordId,
                ReplacedByRecordId = ReplacedByRecordId,
            };

        public override string ToString() => "FormResponseRecordHeaderRow { Content = [REDACTED] }";
    }
}
