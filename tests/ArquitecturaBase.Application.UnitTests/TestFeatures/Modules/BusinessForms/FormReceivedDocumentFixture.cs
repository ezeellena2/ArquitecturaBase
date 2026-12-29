using System.Globalization;
using System.Text;
using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms.Documents;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;

// Task 7: the inbox in memory for the documents capabilities, the validation of a proposal and the capture of a received document: the
// forms with reading, catalog options by code, text or field, repetitions, documents and their history, and a reversible protector bound
// to the document and the kind, like the real one. No provider, no engine.
internal sealed class FormReceivedDocumentFixture : IFormReceivedDocumentRepository, IFormReceivedDocumentReader, IFormReceivedDocumentProtector,
    IFormCatalogItemCodeReader, IFormMissingRequestRepository, IStructuredFormStandardSource
{
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 11, 12, 12, 0, 0, TimeSpan.Zero));
    public List<FormDocumentFormRow> Forms { get; } = [];
    public List<FormDocumentCatalogNameRow> Catalogs { get; } = [];
    public List<(Guid CatalogId, FormDocumentCatalogItemRow Item, IReadOnlyDictionary<string, string> Fields)> Items { get; } = [];
    public List<FormDocumentRepetitionRow> Repetitions { get; } = [];
    /// <summary>Task 9b: responses saved with the values of their duplicate keys; a query finds one only with the same values.</summary>
    public List<(FormDocumentRepetitionRow Row, IReadOnlyList<FormDocumentRepetitionKey> Keys)> SavedKeys { get; } = [];
    /// <summary>Task 9b: the standards the forms copy, none unless a test adds one.</summary>
    public List<StructuredFormStandard> Standards { get; } = [];
    IReadOnlyList<StructuredFormStandard> IStructuredFormStandardSource.Standards => Standards;
    public List<(Guid DefinitionId, string? Sha256, IReadOnlyList<FormDocumentRepetitionKey> Keys)> RepetitionQueries { get; } = [];
    public List<FormReceivedDocument> Documents { get; } = [];
    public List<FormReceivedDocumentEvent> Events { get; } = [];
    public List<BusinessFormMissingTopic> Topics { get; } = [];
    public List<BusinessFormMissingRequest> MissingRequests { get; } = [];
    public List<Guid> Locks { get; } = [];
    /// <summary>The locks taken, in order: a channel source's (<c>source:</c>) and a document's (<c>document:</c>).</summary>
    public List<string> LockOrder { get; } = [];
    /// <summary>What another change did while a document's lock was awaited: it committed first, like a reviewer's.</summary>
    public Action<Guid>? WhileLocking { get; set; }

    public FormReceivedDocumentRecorder Recorder() => new(this, this, this, new FormReceivedDocumentContentPolicy(this), Clock);

    // IFormReceivedDocumentProtector: the JSON behind a marker of its document and kind; another document or kind does not read it.
    public byte[] Protect(Guid documentId, string kind, string json) => Encoding.UTF8.GetBytes($"{documentId:N}|{kind}|{json}");
    public string? Unprotect(Guid documentId, string kind, byte[] protectedValue)
    {
        var text = Encoding.UTF8.GetString(protectedValue);
        var prefix = $"{documentId:N}|{kind}|";
        return text.StartsWith(prefix, StringComparison.Ordinal) ? text[prefix.Length..] : null;
    }

    // IFormCatalogItemCodeReader
    public Task<IReadOnlyDictionary<Guid, string>> ListAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, string>>(Items.Where(item => itemIds.Contains(item.Item.ItemId)).ToDictionary(item => item.Item.ItemId, item => item.Item.Code));
    public Task<IReadOnlyDictionary<string, Guid>> ListActiveAsync(Guid catalogId, IReadOnlyCollection<string> codes, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, Guid>>(Items.Where(item => item.CatalogId == catalogId && codes.Contains(item.Item.Code))
            .ToDictionary(item => item.Item.Code, item => item.Item.ItemId));

    // IFormReceivedDocumentReader
    public Task<IReadOnlyList<FormDocumentFormRow>> ListReadingFormsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FormDocumentFormRow>>(Forms.Where(form => form.ChannelForm && form.DocumentReadingJson is not null).Take(101).ToArray());
    // As the SQL asks it: a form published in a channel whose reading says it is on.
    public Task<bool> ExistsReadingFormAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Forms.Any(form => form.ChannelForm && FormDocumentFormPolicy.Reading(form) is { Enabled: true }));
    public Task<IReadOnlyList<FormDocumentFormNameRow>> ListReadingFormNamesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FormDocumentFormNameRow>>(Forms.Where(form => form.ChannelForm && FormDocumentFormPolicy.Reading(form) is { Enabled: true })
            .Take(100).Select(form => new FormDocumentFormNameRow(form.DefinitionId, form.NameJson, form.Culture)).ToArray());
    public Task<FormDocumentFormRow?> FindActiveFormAsync(Guid definitionId, CancellationToken cancellationToken) =>
        Task.FromResult(Forms.SingleOrDefault(form => form.DefinitionId == definitionId));
    public Task<IReadOnlyList<FormDocumentCatalogNameRow>> ListCatalogNamesAsync(IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FormDocumentCatalogNameRow>>(Catalogs.Where(catalog => catalogIds.Contains(catalog.CatalogId)).ToArray());
    public Task<FormDocumentCatalogItemRow?> FindCatalogItemAsync(Guid catalogId, string field, string value, CancellationToken cancellationToken) =>
        Task.FromResult<FormDocumentCatalogItemRow?>(Items.Where(item => item.CatalogId == catalogId).FirstOrDefault(item => field == FormDocumentLookup.Text
            ? string.Equals(item.Item.TextEs, value, StringComparison.OrdinalIgnoreCase) || string.Equals(item.Item.TextEn, value, StringComparison.OrdinalIgnoreCase)
            : item.Fields.TryGetValue(field, out var found) && found == value).Item);
    public Task<IReadOnlyList<FormDocumentCatalogItemRow>> ListCatalogItemsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FormDocumentCatalogItemRow>>(Items.Where(item => itemIds.Contains(item.Item.ItemId)).Select(item => item.Item).ToArray());
    public Task<IReadOnlyList<FormDocumentRepetitionRow>> ListRepetitionsAsync(Guid definitionId, string? sha256, IReadOnlyList<FormDocumentRepetitionKey> keys,
        Guid? exceptDocumentId, CancellationToken cancellationToken)
    {
        RepetitionQueries.Add((definitionId, sha256, keys));
        // As the reader compares them: every key with the value its question stored, a number by its value.
        var byKeys = SavedKeys.Where(saved => keys.Count > 0 && keys.All(key => saved.Keys.Any(stored => stored.FieldId == key.FieldId && (key.Type == "decimal"
            ? decimal.Parse(stored.Value, CultureInfo.InvariantCulture) == decimal.Parse(key.Value, CultureInfo.InvariantCulture)
            : string.Equals(stored.Value, key.Value, StringComparison.Ordinal))))).Select(saved => saved.Row);
        return Task.FromResult<IReadOnlyList<FormDocumentRepetitionRow>>([.. Repetitions, .. byKeys]);
    }
    public Task<FormReceivedDocumentStoredRow?> FindAsync(Guid documentId, CancellationToken cancellationToken) =>
        Task.FromResult(Documents.Where(document => document.Id == documentId).Select(Row).SingleOrDefault());
    public Task<FormReceivedDocumentStoredRow?> FindBySourceAsync(string channelId, string sourceId, CancellationToken cancellationToken) =>
        Task.FromResult(Documents.Where(document => document.ChannelId == channelId && document.SourceId == sourceId && !document.IsRow).Select(Row).SingleOrDefault());
    public Task<IReadOnlyList<FormReceivedDocumentDecisionRow>> ListProtectedDecisionsAsync(string channelId, string sourceId, Guid senderUserId,
        Guid? choiceDocumentId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FormReceivedDocumentDecisionRow>>((from document in Documents
            join step in Events on document.Id equals step.DocumentId
            where document.ChannelId == channelId && document.SourceId == sourceId && document.SenderUserId == senderUserId && !document.IsRow
                && step.ProtectedDetail != null
                && (choiceDocumentId.HasValue ? document.Id == choiceDocumentId : document.NotSentReason == FormReceivedDocumentNotSentReason.NotSendable)
                && (step.Kind == FormReceivedDocumentEventKind.FormChosen || !choiceDocumentId.HasValue && step.Kind == FormReceivedDocumentEventKind.Received)
            orderby step.AtUtc, step.Id
            select new FormReceivedDocumentDecisionRow(document.Id, step.ProtectedDetail!)).Take(choiceDocumentId.HasValue ? 1 : 3).ToArray());
    public Task<IReadOnlyList<FormReceivedDocumentStoredRow>> ListBySourceAsync(string channelId, string sourceId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FormReceivedDocumentStoredRow>>(Documents.Where(document => document.ChannelId == channelId && document.SourceId == sourceId)
            .OrderBy(document => document.RowOrder).Select(Row).ToArray());
    public Task<FormReceivedDocumentStoredRow?> FindSpreadsheetAsync(string sha256, CancellationToken cancellationToken) =>
        Task.FromResult(Documents.Where(document => document.Sha256 == sha256 && document.IsRow && document.State != FormReceivedDocumentState.Discarded)
            .OrderBy(document => document.ReceivedAtUtc).Select(Row).FirstOrDefault());
    public Task<FormReceivedDocumentPageRow> FindPageAsync(ListFormReceivedDocumentsRequest request, string? searchDigits, string culture, DateTime nowUtc,
        CancellationToken cancellationToken) => throw new NotSupportedException("The inbox list is covered with PostgreSQL.");
    public Task<FormReceivedDocumentStateCounts> CountAsync(DateTime nowUtc, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The inbox counts are covered with PostgreSQL.");
    public Task<IReadOnlyList<FormReceivedDocumentEventRow>> ListEventsAsync(Guid documentId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FormReceivedDocumentEventRow>>(Events.Where(item => item.DocumentId == documentId)
            .Select(item => new FormReceivedDocumentEventRow(item.Id, item.AtUtc, item.Kind.ToString(), item.ActorUserId, null, item.ProtectedDetail)).ToArray());
    public Task<IReadOnlyList<FormDocumentOriginRow>> ListOriginsAsync(IReadOnlyCollection<Guid> sourceReceiptIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FormDocumentOriginRow>>([]);
    public Task<IReadOnlyList<Guid>> ListExpiredIdsAsync(DateTime nowUtc, int retentionDays, int maximum, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>(Documents.Where(document => document.DeleteAfterUtc <= FormReceivedDocument.DeletionCutoff(nowUtc, retentionDays))
            .Select(document => document.Id).Take(maximum).ToArray());
    public Task<IReadOnlyList<Guid>> ListStaleProposedIdsAsync(DateTime nowUtc, int expiryDays, int maximum, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>(Documents.Where(document => document.IsStale(nowUtc, expiryDays)).Select(document => document.Id).Take(maximum).ToArray());
    public Task<IReadOnlyList<string>> ListLiveStorageKeysAsync(IReadOnlyCollection<string> storageKeys, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>(Documents.Select(document => document.StorageKey).OfType<string>().Where(storageKeys.Contains).Distinct().ToArray());
    public Task<IReadOnlyList<FormDocumentVersionRow>> ListVersionsAsync(IReadOnlyCollection<Guid> versionIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FormDocumentVersionRow>>(Forms.Where(form => versionIds.Contains(form.VersionId))
            .Select(form => new FormDocumentVersionRow(form.VersionId, form.DefinitionId, form.NameJson, form.Culture, form.SchemaJson)).ToArray());

    // IFormReceivedDocumentRepository
    public Task LockSourceAsync(string channelId, string sourceId, CancellationToken cancellationToken)
    {
        LockOrder.Add($"source:{channelId}:{sourceId}");
        return Task.CompletedTask;
    }
    public Task LockAsync(Guid documentId, CancellationToken cancellationToken)
    {
        WhileLocking?.Invoke(documentId);
        Locks.Add(documentId);
        LockOrder.Add($"document:{documentId:N}");
        return Task.CompletedTask;
    }
    public Task<FormReceivedDocument?> GetAsync(Guid documentId, CancellationToken cancellationToken) =>
        Task.FromResult(Documents.SingleOrDefault(document => document.Id == documentId));
    public Task<FormReceivedDocument?> GetBySourceAsync(string channelId, string sourceId, CancellationToken cancellationToken) =>
        Task.FromResult(Documents.SingleOrDefault(document => document.ChannelId == channelId && document.SourceId == sourceId && !document.IsRow));
    public Task<bool> ExistsSourceAsync(string channelId, string sourceId, CancellationToken cancellationToken) =>
        Task.FromResult(Documents.Any(document => document.ChannelId == channelId && document.SourceId == sourceId));
    public void Add(FormReceivedDocument document) => Documents.Add(document);
    public void Add(FormReceivedDocumentEvent documentEvent) => Events.Add(documentEvent);
    public void Remove(FormReceivedDocument document) { Documents.Remove(document); Events.RemoveAll(item => item.DocumentId == document.Id); }

    // IFormMissingRequestRepository
    public Task LockAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<BusinessFormMissingRequest?> GetRequestAsync(Guid sourceReceiptId, CancellationToken cancellationToken) =>
        Task.FromResult(MissingRequests.SingleOrDefault(request => request.SourceReceiptId == sourceReceiptId));
    Task<BusinessFormMissingTopic?> IFormMissingRequestRepository.GetAsync(Guid topicId, CancellationToken cancellationToken) =>
        Task.FromResult(Topics.SingleOrDefault(topic => topic.Id == topicId));
    public Task<BusinessFormMissingTopic?> GetByNameAsync(string normalizedName, CancellationToken cancellationToken) =>
        Task.FromResult(Topics.SingleOrDefault(topic => topic.NormalizedName == normalizedName));
    public void Add(BusinessFormMissingTopic topic) => Topics.Add(topic);
    public void Add(BusinessFormMissingRequest request) => MissingRequests.Add(request);

    /// <summary>A published form with these questions, optionally with reading on and copied from a standard with its bound data.</summary>
    public FormDocumentFormRow AddForm(IReadOnlyList<CanonicalFormField> questions, bool reading = true, string? standardKey = null,
        IReadOnlyDictionary<string, Guid>? bindings = null, IReadOnlyList<FormDocumentLookup>? lookups = null, bool appOnly = false, string name = "Comprobante")
    {
        var form = new FormDocumentFormRow(Guid.CreateVersion7(), Guid.CreateVersion7(), 3, "REC", JsonSerializer.Serialize(new Dictionary<string, string> { ["es"] = name, ["en"] = name + " (en)" }),
            "es", JsonSerializer.Serialize(new FormVersionSchema(1, questions), JsonSerializerOptions.Web),
            reading ? JsonSerializer.Serialize(new FormDocumentReading(true, "Un comprobante de transferencia.", lookups ?? []), JsonSerializerOptions.Web) : null,
            standardKey, standardKey is null ? null : 1, bindings is null ? null : JsonSerializer.Serialize(bindings, JsonSerializerOptions.Web), !appOnly)
        { VersionNumber = 1, SubmitLabelJson = "{\"es\":\"Enviar\"}", QuestionCount = questions.Count };
        Forms.Add(form);
        return form;
    }

    /// <summary>Task 9b: a standard whose reading compares these data as its duplicate keys.</summary>
    public static StructuredFormStandard Standard(string key, params string[] duplicateKeys) => new(key, 1, new Dictionary<string, string> { ["es"] = "Transferencia" },
        new Dictionary<string, string> { ["es"] = "Transferencia" }, "REC", "{}", new Dictionary<string, string>(),
        Reading: new(new Dictionary<string, string> { ["es"] = "Un comprobante." }, new Dictionary<string, string> { ["es"] = "Recibí {amount}." },
            duplicateKeys, new Dictionary<string, string>(), new Dictionary<string, string>()));

    public static CanonicalFormField Question(string type, string label, bool required = false, Guid? catalog = null, string? validation = null,
        IReadOnlyList<CanonicalFormChoice>? options = null, FormFileSettings? files = null)
    {
        var id = Guid.CreateVersion7();
        return new(id, "field_" + id.ToString("N"), type, new Dictionary<string, string> { ["es"] = label, ["en"] = label }, null, required,
            type is "shortText" or "longText" ? 120 : null, options, catalog is { } catalogId ? new FormQuestionSource(catalogId) : null, files, Validation: validation);
    }

    private FormReceivedDocumentStoredRow Row(FormReceivedDocument document) => new(document.Id, document.ChannelId, document.SourceId, document.SenderUserId, null,
        document.ReceivedAtUtc, document.StorageKey, document.FileName, document.MediaType, document.Size, document.Sha256, document.Pages,
        document.ProtectedReading, document.ProtectedProposal, document.DefinitionId, document.VersionId,
        Forms.SingleOrDefault(form => form.VersionId == document.VersionId)?.NameJson, Forms.SingleOrDefault(form => form.DefinitionId == document.DefinitionId)?.Prefix,
        document.State, document.ReasonCode, document.DocumentType, document.RecordId, null, document.ReviewedByUserId, null, document.ReviewedAtUtc,
        document.ReplyExpiresAtUtc, document.NotSendable, document.DeleteAfterUtc, document.ExtractionRequestId, document.ExtractionDefinitionId,
        document.ExtractionRequestedAtUtc, document.Revision)
    {
        ExtractionActorUserId = document.ExtractionActorUserId, ExtractionCulture = document.ExtractionCulture, ExtractionTimeZoneId = document.ExtractionTimeZoneId,
        ExtractionContextJson = document.ExtractionContextJson, SheetName = document.SheetName, RowNumber = document.RowNumber, NotSentReason = document.NotSentReason, RowOrder = document.RowOrder,
        RowKind = document.RowKind,
    };
}
