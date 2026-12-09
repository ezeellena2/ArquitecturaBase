using System.Text.Json;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal sealed partial class FormResponseReader
{
    public async Task<FormResponseDetailRow?> FindDetailAsync(Guid id, Guid readerUserId, Guid? ownerUserId, CancellationToken cancellationToken)
    {
        var detail = await (from storedHeader in RecordHeaders(id, ownerUserId, forDetail: true)
            join completed in FormRecordQuery.ByCompletedReceipt(dbContext) on storedHeader.SourceReceiptId equals completed.SourceReceiptId into receipts
            from receiptRecord in receipts.DefaultIfEmpty()
            join published in FormRecordQuery.WithPublication(dbContext) on receiptRecord!.VersionId equals published.Id into versions
            from sealedVersion in versions.DefaultIfEmpty()
            join definition in dbContext.Set<BusinessFormDefinition>().AsNoTracking() on receiptRecord!.DefinitionId equals definition.Id into definitions
            from form in definitions.DefaultIfEmpty()
            join publishedEntry in FormOfferableVersionQuery.PublishedVersions(dbContext)
                on new { Id = receiptRecord!.VersionId, DefinitionId = receiptRecord!.DefinitionId }
                equals new { publishedEntry.Id, publishedEntry.DefinitionId } into entryVersions
            from entryVersion in entryVersions.DefaultIfEmpty()
            select new
            {
                Header = storedHeader,
                Record = receiptRecord,
                Version = sealedVersion,
                RecordId = (Guid?)receiptRecord!.RecordId,
                VersionId = (Guid?)sealedVersion!.Id,
                ReaderIsActive = dbContext.Users.Any(user => user.Id == readerUserId && user.IsActive),
                EntryDefinition = form == null ? null : new FormEntryDefinitionRow(form.Id, form.Prefix, form.ActiveVersionId,
                    form.DeactivatedAtUtc != null, entryVersion == null ? null : new FormEntryVersionRow(entryVersion.Id,
                        entryVersion.Number, entryVersion.NameJson!, entryVersion.SubmitLabelJson!, entryVersion.Culture!, entryVersion.SchemaJson))
                {
                    OriginalCulture = form.Culture,
                    StandardKey = form.StandardKey,
                    StandardBindingsJson = form.StandardBindingsJson,
                },
                CurrentRulesJson = dbContext.Set<BusinessFormRuleSet>().Where(rules => rules.DefinitionId == form!.Id
                    && rules.Id == form!.ActiveRuleSetId).Select(rules => rules.RulesJson).FirstOrDefault(),
                CurrentPdfDesignJson = dbContext.Set<BusinessFormPdfDesign>().Where(design => design.Id == form!.ActivePdfDesignId)
                    .Select(design => design.DesignJson).FirstOrDefault(),
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (detail is null) return null;
        if (detail.RecordId is null) throw new InvalidOperationException("The completed form response receipt is missing.");
        if (detail.VersionId is null) throw new InvalidOperationException("The sealed form publication presentation is missing.");
        var header = await WithCaptureOperatorAsync(detail.Header, cancellationToken);
        var record = detail.Record!;
        var version = detail.Version!.ToVersion();
        var entryDefinition = detail.EntryDefinition ?? throw new InvalidOperationException("The response form is missing.");
        var collections = await FindDetailCollectionsAsync(record.RecordId, cancellationToken);
        var stored = record.WithCollections(version, ReadCollection<FormRecordReferenceRow>(collections.References),
            ReadCollection<FormRecordFileRow>(collections.Files));
        return new(header.WithRecord(stored, version), ReadCollection<FormRecordResultRow>(collections.Results),
            header.EnteredInApp, header.HasSuggestionChain, detail.ReaderIsActive,
            new(entryDefinition, detail.CurrentRulesJson, detail.CurrentPdfDesignJson));
    }

    private async Task<FormResponseRecordHeaderRow?> FindRecordHeaderAsync(Guid id, Guid? ownerUserId, bool forDetail,
        CancellationToken cancellationToken)
    {
        var header = await RecordHeaders(id, ownerUserId, forDetail).SingleOrDefaultAsync(cancellationToken);
        return header is null ? null : await WithCaptureOperatorAsync(header, cancellationToken);
    }

    private IQueryable<FormResponseRecordHeaderRow> RecordHeaders(Guid id, Guid? ownerUserId, bool forDetail) =>
        dbContext.Set<BusinessFormRecord>().AsNoTracking()
            .Where(value => value.Id == id && (ownerUserId == null || value.ActorUserId == ownerUserId))
            .Select(value => new FormResponseRecordHeaderRow
            {
                SourceReceiptId = value.SourceReceiptId,
                SubmittedAtUtc = value.SubmittedAtUtc,
                CreatedAtUtc = value.CreatedAtUtc,
                ActorUserId = value.ActorUserId,
                State = value.State,
                CaptureOriginJson = value.CaptureOriginJson,
                OriginalReceiptId = value.OriginalReceiptId,
                ReplacesRecordId = value.ReplacesRecordId,
                ReplacedByRecordId = value.ReplacedByRecordId,
                HasPdf = dbContext.Set<BusinessFormDocument>().Any(document => document.RecordId == value.Id),
                // An issuance that applied, also its reversal: the zone «Comprobante» keeps its place while the flow is read.
                HasIssuance = dbContext.Set<BusinessFormActionRun>().Any(run => run.RecordId == value.Id && run.Kind == "IssueDocument"
                    && run.State != FormActionRunState.NotApplicable),
                DisplayName = dbContext.Users.Where(user => user.Id == value.ActorUserId).Select(user => user.DisplayName).FirstOrDefault(),
                EnteredInApp = forDetail && value.EnteredInApp,
                HasSuggestionChain = forDetail && (value.OriginRecordId != null
                    || dbContext.Set<BusinessFormRecord>().Any(child => child.OriginRecordId == value.Id)),
            });

    private async Task<FormResponseRecordHeaderRow> WithCaptureOperatorAsync(FormResponseRecordHeaderRow header,
        CancellationToken cancellationToken)
    {
        if (header.CaptureOriginJson is not { } originJson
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

    private sealed record FormResponseRecordHeaderRow
    {
        public Guid SourceReceiptId { get; init; }
        public DateTime SubmittedAtUtc { get; init; }
        public DateTime CreatedAtUtc { get; init; }
        public Guid ActorUserId { get; init; }
        public FormRecordState State { get; init; }
        public string? CaptureOriginJson { get; init; }
        public Guid? OriginalReceiptId { get; init; }
        public Guid? ReplacesRecordId { get; init; }
        public Guid? ReplacedByRecordId { get; init; }
        public bool HasPdf { get; init; }
        public bool HasIssuance { get; init; }
        public string? DisplayName { get; init; }
        public bool EnteredInApp { get; init; }
        public bool HasSuggestionChain { get; init; }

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
