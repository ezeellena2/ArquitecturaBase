using System.Text.Json;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;
namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;
internal sealed partial class FormResponseReader(ApplicationDbContext dbContext, IFormRecordReader records) : IFormResponseReader
{
    public async Task<FormResponseDefinitionRow?> FindDefinitionAsync(Guid id, CancellationToken cancellationToken)
    {
        var definition = await dbContext.Set<BusinessFormDefinition>().AsNoTracking().Where(value => value.Id == id && value.ActiveVersionId != null)
            .Select(value => new { value.Id, value.Prefix, value.ActiveVersionId, value.StandardKey, value.StandardVersion, value.StandardBindingsJson,
                HasApproval = dbContext.Set<BusinessFormRuleSet>().Any(rule => rule.DefinitionId == value.Id && rule.HasApproval
                    && (rule.Id == value.ActiveRuleSetId || dbContext.Set<BusinessFormRecord>().Any(record => record.DefinitionId == value.Id && record.RuleSetId == rule.Id))) })
            .SingleOrDefaultAsync(cancellationToken);
        if (definition is null) return null;
        var versionIds = await dbContext.Set<BusinessFormVersion>().AsNoTracking().Where(version => version.DefinitionId == id
                && (version.Id == definition.ActiveVersionId
                    || dbContext.Set<BusinessFormPublicationOperation>().Any(operation => operation.DefinitionId == id && operation.VersionId == version.Id && operation.State == FormPublicationState.Published)
                    || dbContext.Set<BusinessFormRecord>().Any(record => record.DefinitionId == id && record.VersionId == version.Id)))
            .Select(version => version.Id).ToArrayAsync(cancellationToken);
        var versions = (await records.ListVersionsAsync(versionIds, cancellationToken)).Values.OrderBy(version => version.Number).ToArray();
        var result = new FormResponseDefinitionRow(definition.Id, definition.Prefix, definition.ActiveVersionId!.Value, versions, definition.HasApproval);
        var catalogIds = result.Schemas.Values.SelectMany(schema => schema.Questions)
            .Select(question => question.Source?.Catalog).OfType<Guid>().Distinct().ToArray();
        var catalogs = catalogIds.Length == 0 ? []
            : await dbContext.Set<BusinessFormCatalog>().AsNoTracking().Where(catalog => catalogIds.Contains(catalog.Id))
                .Select(catalog => new CatalogMetadataRow { Id = catalog.Id, ValueType = catalog.ValueType.ToString(), FieldsJson = catalog.FieldsJson, NameJson = catalog.NameJson })
                .ToArrayAsync(cancellationToken);
        var historical = catalogIds.Length == 0 ? [] : await FindHistoricalCatalogFields(id, catalogIds).ToArrayAsync(cancellationToken);
        var catalogFields = ReadCatalogFields(catalogs, historical);
        return result with { CatalogValueTypes = catalogs.ToDictionary(catalog => catalog.Id, catalog => catalog.ValueType), CatalogFields = catalogFields,
            CatalogNames = catalogs.ToDictionary(catalog => catalog.Id, catalog => (IReadOnlyDictionary<string, string>)ReadCatalogName(catalog.NameJson)),
            StandardKey = definition.StandardKey, StandardVersion = definition.StandardVersion, StandardBindingsJson = definition.StandardBindingsJson };
    }
    // The sheet's responses with actions to resolve, without its bar's filters; null while no response of the form ran an action.
    public async Task<int?> CountUnresolvedActionsAsync(FormResponseDefinitionRow definition, CancellationToken cancellationToken)
    {
        if (!await dbContext.Set<BusinessFormActionRun>().AsNoTracking().AnyAsync(run => run.DefinitionId == definition.Id, cancellationToken)) return null;
        return await UnresolvedRecordIds(definition).CountAsync(cancellationToken);
    }
    // From the form's runs to resolve, by their index (DefinitionId, RecordId), to the responses of «Todas» (current, not voided), once
    // each: it reads the form's runs, not every response with an EXISTS.
    private IQueryable<Guid> UnresolvedRecordIds(FormResponseDefinitionRow definition) =>
        FormResponseQuery.Unresolved(dbContext).AsNoTracking().Where(run => run.DefinitionId == definition.Id)
            .Join(Filter(definition, new()), run => run.RecordId, record => record.Id, (run, record) => run.RecordId).Distinct();
    public async Task<PagedResult<FormResponseStoredRow>> ListAsync(FormResponseDefinitionRow definition, ListFormRecordsRequest request, CancellationToken cancellationToken)
    {
        var unresolved = FormResponseQuery.Unresolved(dbContext);
        var page = await Ordered(Filter(definition, request), definition, request)
            .Select(record => new { record.SourceReceiptId, record.SubmittedAtUtc, record.CreatedAtUtc, record.ActorUserId, record.State,
                record.OriginalReceiptId, record.ReplacesRecordId,
                HasPdf = dbContext.Set<BusinessFormDocument>().Any(document => document.RecordId == record.Id),
                HasUnresolvedActions = unresolved.Any(run => run.RecordId == record.Id),
                DisplayName = dbContext.Users.Where(user => user.Id == record.ActorUserId).Select(user => user.DisplayName).FirstOrDefault() })
            .ToPagedResultAsync(request, cancellationToken);
        var hydrated = (await records.FindBatchAsync(page.Items.Select(record => record.SourceReceiptId).ToArray(), definition.VersionsById, cancellationToken)).Rows.ToDictionary(record => record.SourceReceiptId);
        return new(page.Items.Select(record => new FormResponseStoredRow(hydrated[record.SourceReceiptId], record.SubmittedAtUtc,
            new(record.ActorUserId, record.DisplayName), record.CreatedAtUtc, record.State.ToString(), record.HasPdf) { Version = definition.VersionsById[hydrated[record.SourceReceiptId].VersionId],
                OriginalReceiptId = record.OriginalReceiptId, ReplacesRecordId = record.ReplacesRecordId, HasUnresolvedActions = record.HasUnresolvedActions }).ToArray(), page.Page, page.PageSize, page.TotalCount);
    }
    public async Task<FormResponseStoredRow?> FindRecordAsync(Guid id, CancellationToken cancellationToken)
    {
        var record = await dbContext.Set<BusinessFormRecord>().AsNoTracking().Where(value => value.Id == id)
            .Select(value => new { value.SourceReceiptId, value.SubmittedAtUtc, value.CreatedAtUtc, value.ActorUserId, value.State, value.CaptureOriginJson,
                value.OriginalReceiptId, value.ReplacesRecordId, value.ReplacedByRecordId,
                HasPdf = dbContext.Set<BusinessFormDocument>().Any(document => document.RecordId == value.Id),
                // An issuance that applied, also its reversal: the zone «Comprobante» keeps its place while the flow is read.
                HasIssuance = dbContext.Set<BusinessFormActionRun>().Any(run => run.RecordId == value.Id && run.Kind == "IssueDocument"
                    && run.State != FormActionRunState.NotApplicable),
                DisplayName = dbContext.Users.Where(user => user.Id == value.ActorUserId).Select(user => user.DisplayName).FirstOrDefault() }).SingleOrDefaultAsync(cancellationToken);
        if (record is null) return null;
        FormAuthorResponse? captureOperator = null;
        if (record.CaptureOriginJson is { } originJson
            && JsonSerializer.Deserialize<FormRecordCaptureOriginSnapshot>(originJson, JsonSerializerOptions.Web)?.Origin.OperatorUserId is { } operatorId)
        {
            var displayName = await dbContext.Users.AsNoTracking().Where(user => user.Id == operatorId)
                .Select(user => user.DisplayName).SingleOrDefaultAsync(cancellationToken);
            captureOperator = new(operatorId, displayName);
        }
        var batch = await records.FindBatchAsync([record.SourceReceiptId], null, cancellationToken);
        var stored = batch.Rows.Single();
        return new(stored, record.SubmittedAtUtc, new(record.ActorUserId, record.DisplayName), record.CreatedAtUtc, record.State.ToString(), record.HasPdf) { Version = batch.Versions[stored.VersionId], HasIssuance = record.HasIssuance, CaptureOriginJson = record.CaptureOriginJson, CaptureOperator = captureOperator,
            OriginalReceiptId = record.OriginalReceiptId, ReplacesRecordId = record.ReplacesRecordId, ReplacedByRecordId = record.ReplacedByRecordId };
    }
    public Task<bool> ExistsByActorAsync(Guid recordId, Guid actorUserId, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormRecord>().AsNoTracking().AnyAsync(record => record.Id == recordId && record.ActorUserId == actorUserId, cancellationToken);
    public async Task<IReadOnlyList<Guid>> ListExportIdsAsync(FormResponseDefinitionRow definition, ListFormRecordsRequest request, int limit, CancellationToken cancellationToken) =>
        await Ordered(Filter(definition, request), definition, request).Take(limit).Select(record => record.SourceReceiptId).ToArrayAsync(cancellationToken);
    public async Task<IReadOnlyList<FormResponseStoredRow>> ListByReceiptIdsAsync(FormResponseDefinitionRow definition, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Set<BusinessFormRecord>().AsNoTracking().Where(record => ids.Contains(record.SourceReceiptId))
            .Select(record => new { record.SourceReceiptId, record.SubmittedAtUtc, record.CreatedAtUtc, record.ActorUserId, record.State,
                record.OriginalReceiptId, record.ReplacesRecordId,
                HasPdf = dbContext.Set<BusinessFormDocument>().Any(document => document.RecordId == record.Id),
                DisplayName = dbContext.Users.Where(user => user.Id == record.ActorUserId).Select(user => user.DisplayName).FirstOrDefault() }).ToArrayAsync(cancellationToken);
        var hydrated = (await records.FindBatchAsync(ids, definition.VersionsById, cancellationToken)).Rows.ToDictionary(record => record.SourceReceiptId);
        return rows.Select(record => new FormResponseStoredRow(hydrated[record.SourceReceiptId], record.SubmittedAtUtc,
            new(record.ActorUserId, record.DisplayName), record.CreatedAtUtc,record.State.ToString(), record.HasPdf) { Version = definition.VersionsById[hydrated[record.SourceReceiptId].VersionId],
                OriginalReceiptId = record.OriginalReceiptId, ReplacesRecordId = record.ReplacesRecordId }).ToArray();
    }
    public Task<long?> FindLatestNumberAsync(Guid id, CancellationToken cancellationToken) => dbContext.Set<BusinessFormDefinition>().AsNoTracking()
        .Where(value => value.Id == id && value.ActiveVersionId != null).Select(value => (long?)value.LastRecordNumber).SingleOrDefaultAsync(cancellationToken);
    private static string Text(IReadOnlyDictionary<string, string> translations, string culture) =>
        translations.TryGetValue(culture, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value : translations[culture == "en" ? "es" : "en"];
}
