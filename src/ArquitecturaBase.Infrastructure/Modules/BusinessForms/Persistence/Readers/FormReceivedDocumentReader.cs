using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms.Documents;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

// Task 7: the reads of the documents capabilities and of the inbox «Documentos recibidos», without tracking and filtered in SQL before
// ordering: the forms with reading (the channel's active versions, or any active published version for the fixed form), the catalog
// options a reading fills, the repetitions of a document in a form, the inbox with its filters, number search, counts and the forms and
// senders to filter by (each counted under the other filters, at most 100 with the selected one always in, marking the cut), the groups of
// similar unclassified documents (DOC6, under every filter but the state's), a document
// with its history, the origin of the responses passed from it (with the document's file name) and the copies the live documents keep.
internal sealed class FormReceivedDocumentReader(ApplicationDbContext dbContext) : IFormReceivedDocumentReader
{
    private const int MaxForms = 101;
    private const int MaxFormNames = 100;
    private const int MaxEvents = 200;
    private const int MaxFacets = 100;
    // DOC6: the notice shows the largest few groups of similar documents; a group starts at «Sugerir armar un formulario desde» (RC4-A).
    private const int MaxGroups = 5;
    private const string ReadingOn = """{"enabled":true}""";

    // Every column with a datum (OT1-C), by the id of its column in the front and by what its row shows, with the same subqueries as the
    // rows: the map is the instance's, built with the reader's language and the moment a proposed one stops waiting for its person.
    private Dictionary<string, Expression<Func<FormReceivedDocument, object?>>> Sortable(string culture, DateTime nowUtc)
    {
        var nameColumn = culture == "en" ? "DisplayNameEn" : "DisplayNameEs";
        var otherColumn = culture == "en" ? "DisplayNameEs" : "DisplayNameEn";
        return new(StringComparer.OrdinalIgnoreCase)
        {
            ["receivedAtUtc"] = document => document.ReceivedAtUtc,
            // The file's name; a row of a spreadsheet shows its spreadsheet's.
            ["document"] = document => document.FileName,
            // The name of the account that sent it; one without it shows «Persona desconocida» and goes last.
            ["sender"] = document => dbContext.Users.Where(user => user.Id == document.SenderUserId).Select(user => user.DisplayName).FirstOrDefault(),
            // The name of its version in the reader's language or, without it, in the other one.
            ["form"] = document => dbContext.Set<BusinessFormVersion>().Where(version => version.Id == document.VersionId)
                .Select(version => string.IsNullOrEmpty(EF.Property<string>(version, nameColumn))
                    ? EF.Property<string>(version, otherColumn) : EF.Property<string>(version, nameColumn))
                .FirstOrDefault(),
            // In the order of the circuit, as the row reads it: proposed and waiting for its person, for the team, unclassified, confirmed and
            // discarded.
            ["state"] = document => new
            {
                document.State,
                ForReview = document.State == FormReceivedDocumentState.Proposed
                    && (document.NotSendable || document.ReplyExpiresAtUtc == null || document.ReplyExpiresAtUtc <= nowUtc),
            },
            ["deleteAfterUtc"] = document => document.DeleteAfterUtc,
            // The number of its response reads as the form's prefix and its counter, so it sorts by both. Without a response both are
            // empty, also for a proposed one that already names its form: the empty rows tie and keep the usual order.
            ["record"] = document => new
            {
                Prefix = document.RecordId == null ? null : dbContext.Set<BusinessFormDefinition>()
                    .Where(definition => definition.Id == document.DefinitionId).Select(definition => definition.Prefix).FirstOrDefault(),
                Number = dbContext.Set<BusinessFormRecord>().Where(record => record.Id == document.RecordId).Select(record => (long?)record.Number)
                    .FirstOrDefault(),
            },
        };
    }

    public async Task<IReadOnlyList<FormDocumentFormRow>> ListReadingFormsAsync(CancellationToken cancellationToken) =>
        await Forms(FormOfferableVersionQuery.ChannelFormVersions(dbContext).Where(version => version.DocumentReadingJson != null))
            .Take(MaxForms).ToListAsync(cancellationToken);

    public Task<bool> ExistsReadingFormAsync(CancellationToken cancellationToken) =>
        FormOfferableVersionQuery.ChannelFormVersions(dbContext)
            .AnyAsync(version => version.DocumentReadingJson != null && EF.Functions.JsonContains(version.DocumentReadingJson, ReadingOn), cancellationToken);

    public async Task<IReadOnlyList<FormDocumentFormNameRow>> ListReadingFormNamesAsync(CancellationToken cancellationToken) =>
        await (from version in FormOfferableVersionQuery.ChannelFormVersions(dbContext)
               where version.DocumentReadingJson != null && EF.Functions.JsonContains(version.DocumentReadingJson, ReadingOn)
               join definition in dbContext.Set<BusinessFormDefinition>().AsNoTracking() on version.DefinitionId equals definition.Id
               orderby definition.Id
               select new FormDocumentFormNameRow(definition.Id, version.NameJson!, version.Culture!)).Take(MaxFormNames).ToListAsync(cancellationToken);

    public Task<FormDocumentFormRow?> FindActiveFormAsync(Guid definitionId, CancellationToken cancellationToken) =>
        Forms(FormOfferableVersionQuery.Versions(dbContext).Where(version => version.DefinitionId == definitionId)).SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<FormDocumentCatalogNameRow>> ListCatalogNamesAsync(IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken) =>
        await dbContext.Set<BusinessFormCatalog>().AsNoTracking().Where(catalog => catalogIds.Contains(catalog.Id))
            .Select(catalog => new FormDocumentCatalogNameRow(catalog.Id, catalog.NameJson, catalog.OriginalCulture)).ToListAsync(cancellationToken);

    public async Task<FormDocumentCatalogItemRow?> FindCatalogItemAsync(Guid catalogId, string field, string value, CancellationToken cancellationToken)
    {
        var items = dbContext.Set<BusinessFormCatalogItem>().AsNoTracking().Where(item => item.CatalogId == catalogId && item.IsActive);
        if (field == FormDocumentLookup.Text)
        {
            var text = LikePatterns.Exact(value.Trim());
            items = items.Where(item => item.TextEs != null && EF.Functions.ILike(item.TextEs, text, LikePatterns.EscapeCharacter)
                || item.TextEn != null && EF.Functions.ILike(item.TextEn, text, LikePatterns.EscapeCharacter));
        }
        else
        {
            if (!Guid.TryParseExact(field, "D", out var fieldId)) return null;
            var fieldsJson = await dbContext.Set<BusinessFormCatalog>().AsNoTracking().Where(catalog => catalog.Id == catalogId)
                .Select(catalog => catalog.FieldsJson).SingleOrDefaultAsync(cancellationToken);
            if (fieldsJson is null || JsonSerializer.Deserialize<BusinessFormCatalogField[]>(fieldsJson, JsonSerializerOptions.Web)?
                    .Any(item => item.Id == fieldId && item.IsActive) != true) return null;
            // An option keeps its field values by the field's Id, as every catalog filter compares them.
            var containment = JsonSerializer.Serialize(new Dictionary<string, string> { [fieldId.ToString("D")] = value.Trim() });
            items = items.Where(item => EF.Functions.JsonContains(item.FieldValuesJson, containment));
        }
        return await items.OrderBy(item => item.Position).ThenBy(item => item.Id)
            .Select(item => new FormDocumentCatalogItemRow(item.Id, item.Code, item.TextEs, item.TextEn)).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<FormDocumentCatalogItemRow>> ListCatalogItemsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken) =>
        await dbContext.Set<BusinessFormCatalogItem>().AsNoTracking().Where(item => itemIds.Contains(item.Id))
            .Select(item => new FormDocumentCatalogItemRow(item.Id, item.Code, item.TextEs, item.TextEn)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<FormDocumentRepetitionRow>> ListRepetitionsAsync(Guid definitionId, string? sha256, IReadOnlyList<FormDocumentRepetitionKey> keys,
        Guid? exceptDocumentId, CancellationToken cancellationToken)
    {
        var current = dbContext.Set<BusinessFormRecord>().AsNoTracking()
            .Where(record => record.DefinitionId == definitionId && record.ReplacedByRecordId == null && record.State != FormRecordState.Voided);
        var found = new List<FormDocumentRepetitionRow>();
        // A row of a spreadsheet (VC1-A) comes without a SHA-256: it never compares a file, only its data.
        var byFile = sha256 is null ? null : await (from record in current
                            join file in dbContext.Set<BusinessFormRecordFile>().AsNoTracking() on record.Id equals file.RecordId
                            join stored in dbContext.Set<StoredFile>().AsNoTracking() on file.FileId equals stored.Id
                            where stored.Sha256 == sha256
                            orderby record.SubmittedAtUtc, record.Id
                            select new FormDocumentRepetitionRow(record.SubmittedAtUtc, record.Id, record.Number, null)).FirstOrDefaultAsync(cancellationToken);
        if (byFile is not null) found.Add(byFile);
        if (keys.Count > 0)
        {
            var byKeys = current;
            foreach (var key in keys) byKeys = byKeys.Where(Matches(definitionId, key));
            var match = await byKeys.OrderBy(record => record.SubmittedAtUtc).ThenBy(record => record.Id)
                .Select(record => new FormDocumentRepetitionRow(record.SubmittedAtUtc, record.Id, record.Number, null)).FirstOrDefaultAsync(cancellationToken);
            if (match is not null) found.Add(match);
        }
        var inInbox = sha256 is null ? null : await dbContext.Set<FormReceivedDocument>().AsNoTracking()
            .Where(document => document.DefinitionId == definitionId && document.Sha256 == sha256 && document.State != FormReceivedDocumentState.Discarded
                && (exceptDocumentId == null || document.Id != exceptDocumentId))
            .OrderBy(document => document.ReceivedAtUtc).ThenBy(document => document.Id)
            .Select(document => new FormDocumentRepetitionRow(document.ReceivedAtUtc, document.RecordId,
                dbContext.Set<BusinessFormRecord>().Where(record => record.Id == document.RecordId).Select(record => (long?)record.Number).FirstOrDefault(),
                document.Id)).FirstOrDefaultAsync(cancellationToken);
        if (inInbox is not null) found.Add(inInbox);
        return found.OrderBy(row => row.AtUtc).Take(2).ToArray();
    }

    public Task<FormReceivedDocumentStoredRow?> FindAsync(Guid documentId, CancellationToken cancellationToken) =>
        Rows(dbContext.Set<FormReceivedDocument>().AsNoTracking().Where(document => document.Id == documentId)).SingleOrDefaultAsync(cancellationToken);

    public Task<FormReceivedDocumentStoredRow?> FindBySourceAsync(string channelId, string sourceId, CancellationToken cancellationToken) =>
        Rows(dbContext.Set<FormReceivedDocument>().AsNoTracking()
            .Where(document => document.ChannelId == channelId && document.SourceId == sourceId && document.RowNumber == null))
            .SingleOrDefaultAsync(cancellationToken);

    // A file kept directly for the team has no reply deadline. It never requested a send.
    public Task<bool> ExistsNotSendableAsync(string channelId, string sourceId, Guid senderUserId, CancellationToken cancellationToken) =>
        dbContext.Set<FormReceivedDocument>().AsNoTracking().AnyAsync(document => document.ChannelId == channelId && document.SourceId == sourceId
            && document.SenderUserId == senderUserId && document.RowNumber == null && document.ReplyExpiresAtUtc != null
            && document.NotSentReason == FormReceivedDocumentNotSentReason.NotSendable, cancellationToken);

    public Task<byte[]?> FindProtectedChoiceAsync(string channelId, string sourceId, Guid senderUserId, Guid documentId, CancellationToken cancellationToken) =>
        (from document in dbContext.Set<FormReceivedDocument>().AsNoTracking()
         join step in dbContext.Set<FormReceivedDocumentEvent>().AsNoTracking() on document.Id equals step.DocumentId
         where document.Id == documentId && document.ChannelId == channelId && document.SourceId == sourceId
            && document.SenderUserId == senderUserId && document.RowNumber == null
            && step.Kind == FormReceivedDocumentEventKind.FormChosen && step.ProtectedDetail != null
         orderby step.AtUtc, step.Id
         select step.ProtectedDetail).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<FormReceivedDocumentStoredRow>> ListBySourceAsync(string channelId, string sourceId, CancellationToken cancellationToken) =>
        await Rows(dbContext.Set<FormReceivedDocument>().AsNoTracking().Where(document => document.ChannelId == channelId && document.SourceId == sourceId)
            .OrderBy(document => document.RowOrder).ThenBy(document => document.Id).Take(StructuredAttachmentLimits.MaximumLoadingRows + 1))
            .ToListAsync(cancellationToken);

    public Task<FormReceivedDocumentStoredRow?> FindSpreadsheetAsync(string sha256, CancellationToken cancellationToken) =>
        Rows(dbContext.Set<FormReceivedDocument>().AsNoTracking()
            .Where(document => document.Sha256 == sha256 && document.RowNumber != null && document.State != FormReceivedDocumentState.Discarded)
            .OrderBy(document => document.ReceivedAtUtc).ThenBy(document => document.Id).Take(1))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<FormReceivedDocumentPageRow> FindPageAsync(ListFormReceivedDocumentsRequest request, string? searchDigits, string culture,
        DateTime nowUtc, CancellationToken cancellationToken)
    {
        var documents = dbContext.Set<FormReceivedDocument>().AsNoTracking();
        if (request.ReceivedFromUtc is { } from) documents = documents.Where(document => document.ReceivedAtUtc >= from);
        if (request.ReceivedToUtc is { } to) documents = documents.Where(document => document.ReceivedAtUtc < to);
        if (searchDigits is not null)
        {
            // Only digits reach the query, as the prefix of one of the numbers kept.
            var query = searchDigits + ":*";
            documents = documents.Where(document => EF.Functions.ToTsVector("simple", document.SearchText).Matches(EF.Functions.ToTsQuery("simple", query)));
        }
        // The counts per state, the forms and the senders are each counted under the other filters, never their own.
        var counts = await CountAsync(OfSender(OfForm(documents, request), request), nowUtc, cancellationToken);
        var (forms, formsTruncated) = await FormFacetsAsync(InState(OfSender(documents, request), request.States, nowUtc), request.DefinitionIds, cancellationToken);
        var (senders, sendersTruncated) = await SenderFacetsAsync(InState(OfForm(documents, request), request.States, nowUtc), request.SenderUserIds,
            cancellationToken);
        var filtered = InState(OfSender(OfForm(documents, request), request), request.States, nowUtc);
        var page = await Sorted(filtered, request, culture, nowUtc).ToPagedResultAsync(request, cancellationToken);
        // The groups of similar documents are unclassified by definition: every other filter applies, never the state's.
        var groups = await GroupsAsync(OfSender(OfForm(documents, request), request), cancellationToken);
        return new FormReceivedDocumentPageRow(page.Items, page.TotalCount, counts, forms, formsTruncated, senders, sendersTruncated) { Groups = groups };
    }

    // DOC6: the pending, reviewed topics (F7-1) of «Formularios que faltan» that at least «Sugerir armar un formulario desde» unclassified documents share (none of an existing draft from
    // documents, and no topic one exists for), the largest first, each with how many and the newest of them, up to a request's documents. One
    // query: the largest groups, and each one's newest documents by a lateral join, never a query per group.
    private async Task<IReadOnlyList<FormReceivedDocumentGroupRow>> GroupsAsync(IQueryable<FormReceivedDocument> documents, CancellationToken ct)
    {
        var minimum = (await FormSettingsQuery.FindAsync(dbContext, ct)).SimilarDocumentsToSuggest;
        var drafted = FormReceivedDocumentQuery.Drafted(dbContext);
        var grouped = from document in FormReceivedDocumentQuery.Groupable(dbContext, documents)
                      join request in dbContext.Set<BusinessFormMissingRequest>().AsNoTracking() on document.Id equals request.SourceReceiptId
                      join topic in dbContext.Set<BusinessFormMissingTopic>().AsNoTracking() on request.TopicId equals topic.Id
                      where topic.State == BusinessFormMissingTopicState.Pending && topic.ReviewedAtUtc != null && !drafted.Any(proposal => proposal.TopicId == topic.Id)
                      select new { document.Id, document.ReceivedAtUtc, TopicId = topic.Id, topic.Name };
        var largest = grouped.GroupBy(row => new { row.TopicId, row.Name }).Select(group => new { group.Key.TopicId, group.Key.Name, Count = group.Count() })
            .Where(group => group.Count >= minimum).OrderByDescending(group => group.Count).ThenBy(group => group.TopicId).Take(MaxGroups);
        var rows = await (from topic in largest
                          from document in grouped.Where(row => row.TopicId == topic.TopicId).OrderByDescending(row => row.ReceivedAtUtc)
                              .ThenByDescending(row => row.Id).Take(FormDocumentProposal.MaxDocuments)
                          select new { topic.TopicId, topic.Name, topic.Count, document.Id, document.ReceivedAtUtc }).ToListAsync(ct);
        return [.. rows.GroupBy(row => (row.TopicId, row.Name, row.Count)).OrderByDescending(group => group.Key.Count).ThenBy(group => group.Key.TopicId)
            .Select(group => new FormReceivedDocumentGroupRow(group.Key.TopicId, group.Key.Name, group.Key.Count,
                [.. group.OrderByDescending(row => row.ReceivedAtUtc).ThenByDescending(row => row.Id).Select(row => row.Id)]))];
    }

    // F38: the menu counts only the two open states (what the state and date index covers), never the confirmed or discarded ones.
    public Task<FormReceivedDocumentStateCounts> CountAsync(DateTime nowUtc, CancellationToken cancellationToken) =>
        CountAsync(dbContext.Set<FormReceivedDocument>().AsNoTracking()
            .Where(document => document.State == FormReceivedDocumentState.Proposed || document.State == FormReceivedDocumentState.Unclassified), nowUtc, cancellationToken);

    // The latest steps of a document's history, oldest first: a history that grows (reopened, read again) never makes the detail unbounded.
    public async Task<IReadOnlyList<FormReceivedDocumentEventRow>> ListEventsAsync(Guid documentId, CancellationToken cancellationToken) =>
        (await dbContext.Set<FormReceivedDocumentEvent>().AsNoTracking().Where(item => item.DocumentId == documentId)
            .OrderByDescending(item => item.AtUtc).ThenByDescending(item => item.Id).Take(MaxEvents)
            .Select(item => new FormReceivedDocumentEventRow(item.Id, item.AtUtc, item.Kind.ToString(), item.ActorUserId,
                dbContext.Users.Where(user => user.Id == item.ActorUserId).Select(user => user.DisplayName).FirstOrDefault(), item.ProtectedDetail))
            .ToListAsync(cancellationToken)).OrderBy(item => item.AtUtc).ThenBy(item => item.Id).ToArray();

    public async Task<IReadOnlyList<FormDocumentOriginRow>> ListOriginsAsync(IReadOnlyCollection<Guid> sourceReceiptIds, CancellationToken cancellationToken) =>
        await (from document in dbContext.Set<FormReceivedDocument>().AsNoTracking()
               join record in dbContext.Set<BusinessFormRecord>().AsNoTracking() on document.RecordId equals record.Id
               where document.ReviewedByUserId != null && document.ReviewedAtUtc != null && sourceReceiptIds.Contains(record.SourceReceiptId)
               select new FormDocumentOriginRow(record.SourceReceiptId, document.ReviewedByUserId!.Value,
                   dbContext.Users.Where(user => user.Id == document.ReviewedByUserId).Select(user => user.DisplayName).FirstOrDefault(),
                   document.ReviewedAtUtc!.Value, document.Id, document.FileName)
               {
                   SheetName = document.SheetName, RowNumber = document.RowNumber, ReceivedAtUtc = document.ReceivedAtUtc,
               }).ToListAsync(cancellationToken);

    // RC1-A: the anchor of each one (its discard plus the default ninety days) against the cutoff of «Borrar los descartados».
    public async Task<IReadOnlyList<Guid>> ListExpiredIdsAsync(DateTime nowUtc, int retentionDays, int maximum, CancellationToken cancellationToken)
    {
        var cutoff = FormReceivedDocument.DeletionCutoff(nowUtc, retentionDays);
        return await dbContext.Set<FormReceivedDocument>().AsNoTracking()
            .Where(document => document.DeleteAfterUtc != null && document.DeleteAfterUtc <= cutoff
                && (document.State == FormReceivedDocumentState.Discarded || document.State == FormReceivedDocumentState.Unclassified))
            .OrderBy(document => document.DeleteAfterUtc).ThenBy(document => document.Id).Select(document => document.Id).Take(maximum)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> ListStaleProposedIdsAsync(DateTime nowUtc, int expiryDays, int maximum, CancellationToken cancellationToken)
    {
        var cutoff = FormReceivedDocument.StaleCutoff(nowUtc, expiryDays);
        return await dbContext.Set<FormReceivedDocument>().AsNoTracking()
            .Where(document => document.State == FormReceivedDocumentState.Proposed
                && (document.NotSendable || document.ReplyExpiresAtUtc == null || document.ReplyExpiresAtUtc <= nowUtc)
                && (document.ReplyExpiresAtUtc == null || document.ReplyExpiresAtUtc <= cutoff) && (document.ModifiedAtUtc ?? document.CreatedAtUtc) <= cutoff)
            .OrderBy(document => document.CreatedAtUtc).ThenBy(document => document.Id).Select(document => document.Id).Take(maximum)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<string>> ListLiveStorageKeysAsync(IReadOnlyCollection<string> storageKeys, CancellationToken cancellationToken) =>
        await dbContext.Set<FormReceivedDocument>().AsNoTracking().Where(document => document.StorageKey != null && storageKeys.Contains(document.StorageKey))
            .Select(document => document.StorageKey!).Distinct().ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<FormDocumentVersionRow>> ListVersionsAsync(IReadOnlyCollection<Guid> versionIds, CancellationToken cancellationToken) =>
        await dbContext.Set<BusinessFormVersion>().AsNoTracking().Where(version => versionIds.Contains(version.Id) && version.NameJson != null && version.Culture != null)
            .Select(version => new FormDocumentVersionRow(version.Id, version.DefinitionId, version.NameJson!, version.Culture!, version.SchemaJson))
            .ToListAsync(cancellationToken);

    private IQueryable<FormDocumentFormRow> Forms(IQueryable<BusinessFormVersion> versions) =>
        from version in versions
        join definition in dbContext.Set<BusinessFormDefinition>().AsNoTracking() on version.DefinitionId equals definition.Id
        orderby definition.Id
        select new FormDocumentFormRow(definition.Id, version.Id, definition.Revision, definition.Prefix, version.NameJson!, version.Culture!,
            version.SchemaJson, version.DocumentReadingJson, definition.StandardKey, definition.StandardVersion, definition.StandardBindingsJson, !version.AppOnly && (version.SealedChannelModes == null
                || (version.SealedChannelModes & FormChannelModes.ChannelForm) == FormChannelModes.ChannelForm))
        {
            VersionNumber = version.Number, SubmitLabelJson = version.SubmitLabelJson!, QuestionCount = version.QuestionCount!.Value,
            Icon = definition.Icon,
        };

    private IQueryable<FormReceivedDocumentStoredRow> Rows(IQueryable<FormReceivedDocument> documents) => FormReceivedDocumentQuery.DetailRows(dbContext, documents);

    // The filtered documents in the asked order, the newest first without one and to break ties, as rows and without running them.
    private IQueryable<FormReceivedDocumentStoredRow> Sorted(IQueryable<FormReceivedDocument> documents, ListFormReceivedDocumentsRequest request,
        string culture, DateTime nowUtc) =>
        FormReceivedDocumentQuery.ListRows(dbContext, documents.ApplySort(SortDescriptor.Parse(request.Sort), Sortable(culture, nowUtc), new("receivedAtUtc", true), document => document.Id));

    private static async Task<FormReceivedDocumentStateCounts> CountAsync(IQueryable<FormReceivedDocument> documents, DateTime nowUtc, CancellationToken ct)
    {
        var counts = await documents.GroupBy(document => 1).Select(group => new
        {
            Proposed = group.Count(document => document.State == FormReceivedDocumentState.Proposed),
            ForReview = group.Count(document => document.State == FormReceivedDocumentState.Proposed
                && (document.NotSendable || document.ReplyExpiresAtUtc == null || document.ReplyExpiresAtUtc <= nowUtc)),
            Unclassified = group.Count(document => document.State == FormReceivedDocumentState.Unclassified),
            Confirmed = group.Count(document => document.State == FormReceivedDocumentState.Confirmed),
            Discarded = group.Count(document => document.State == FormReceivedDocumentState.Discarded),
        }).FirstOrDefaultAsync(ct);
        return counts is null ? new(0, 0, 0, 0, 0) : new(counts.Proposed, counts.ForReview, counts.Unclassified, counts.Confirmed, counts.Discarded);
    }

    private static Expression<Func<FormReceivedDocument, bool>> ForReview(DateTime nowUtc) => document => document.State == FormReceivedDocumentState.Proposed
        && (document.NotSendable || document.ReplyExpiresAtUtc == null || document.ReplyExpiresAtUtc <= nowUtc);

    private static IQueryable<FormReceivedDocument> OfForm(IQueryable<FormReceivedDocument> documents, ListFormReceivedDocumentsRequest request) =>
        request.DefinitionIds is { Count: > 0 } ids ? documents.Where(document => document.DefinitionId != null && ids.Contains(document.DefinitionId.Value)) : documents;

    private static IQueryable<FormReceivedDocument> OfSender(IQueryable<FormReceivedDocument> documents, ListFormReceivedDocumentsRequest request) =>
        request.SenderUserIds is { Count: > 0 } ids ? documents.Where(document => ids.Contains(document.SenderUserId)) : documents;

    private static IQueryable<FormReceivedDocument> InState(IQueryable<FormReceivedDocument> documents, IReadOnlyList<string> states, DateTime nowUtc) =>
        documents.WhereAny([.. states.Select(state => InState(state, nowUtc))]);

    private static Expression<Func<FormReceivedDocument, bool>> InState(string state, DateTime nowUtc) => state switch
    {
        "proposed" => document => document.State == FormReceivedDocumentState.Proposed,
        "forReview" => ForReview(nowUtc),
        "unclassified" => document => document.State == FormReceivedDocumentState.Unclassified,
        "confirmed" => document => document.State == FormReceivedDocumentState.Confirmed,
        "discarded" => document => document.State == FormReceivedDocumentState.Discarded,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown received document state."),
    };

    // The forms with documents, the most first, one row each, by the name of its active version or, for one without it, of its documents'.
    private async Task<(IReadOnlyList<FormReceivedDocumentFormFacetRow> Rows, bool Truncated)> FormFacetsAsync(IQueryable<FormReceivedDocument> documents,
        IReadOnlyList<Guid> selected, CancellationToken ct)
    {
        var (counted, truncated) = await FacetAsync(documents.Where(document => document.DefinitionId != null), document => document.DefinitionId!.Value,
            selected, ct);
        if (counted.Count == 0) return ([], truncated);
        var ids = counted.Select(row => row.Key).ToArray();
        var names = await dbContext.Set<BusinessFormDefinition>().AsNoTracking().Where(definition => ids.Contains(definition.Id))
            .Select(definition => new
            {
                definition.Id,
                NameJson = dbContext.Set<BusinessFormVersion>().Where(version => version.Id == definition.ActiveVersionId).Select(version => version.NameJson).FirstOrDefault(),
            }).ToDictionaryAsync(row => row.Id, row => row.NameJson, ct);
        var missing = ids.Where(id => names.GetValueOrDefault(id) is null).ToArray();
        if (missing.Length > 0)
        {
            var versionIds = dbContext.Set<FormReceivedDocument>()
                .Where(document => document.DefinitionId != null && missing.Contains(document.DefinitionId.Value) && document.VersionId != null)
                .Select(document => document.VersionId!.Value);
            var versions = await dbContext.Set<BusinessFormVersion>().AsNoTracking().Where(version => versionIds.Contains(version.Id) && version.NameJson != null)
                .Select(version => new { version.DefinitionId, version.Number, version.NameJson }).ToListAsync(ct);
            foreach (var version in versions.GroupBy(row => row.DefinitionId))
                names[version.Key] = version.MaxBy(row => row.Number)!.NameJson;
        }
        return (counted.Select(row => new FormReceivedDocumentFormFacetRow(row.Key, names.GetValueOrDefault(row.Key), row.Count)).ToArray(), truncated);
    }

    // The people who sent documents, the most first, by the name of their account.
    private async Task<(IReadOnlyList<FormReceivedDocumentSenderFacetRow> Rows, bool Truncated)> SenderFacetsAsync(IQueryable<FormReceivedDocument> documents,
        IReadOnlyList<Guid> selected, CancellationToken ct)
    {
        var (counted, truncated) = await FacetAsync(documents, document => document.SenderUserId, selected, ct);
        if (counted.Count == 0) return ([], truncated);
        var ids = counted.Select(row => row.Key).ToArray();
        var names = await dbContext.Users.Where(user => ids.Contains(user.Id)).Select(user => new { user.Id, user.DisplayName })
            .ToDictionaryAsync(user => user.Id, user => user.DisplayName, ct);
        return (counted.Select(row => new FormReceivedDocumentSenderFacetRow(row.Key, names.GetValueOrDefault(row.Key), row.Count)).ToArray(), truncated);
    }

    // A facet: the first MaxFacets keys with the most documents, reading one more to know it cuts, and always the selected keys with their
    // counts under the same filters (even zero), each in the place its count gives it; the last ones not selected give them theirs.
    private static async Task<(List<(Guid Key, int Count)> Rows, bool Truncated)> FacetAsync(IQueryable<FormReceivedDocument> documents,
        Expression<Func<FormReceivedDocument, Guid>> key, IReadOnlyList<Guid> selected, CancellationToken ct)
    {
        var read = await documents.GroupBy(key).Select(group => new { group.Key, Count = group.Count() })
            .OrderByDescending(group => group.Count).ThenBy(group => group.Key).Take(MaxFacets + 1).ToListAsync(ct);
        var rows = read.Take(MaxFacets).Select(group => (group.Key, group.Count)).ToList();
        var truncated = read.Count > MaxFacets;
        var missing = selected.Except(rows.Select(row => row.Key)).ToArray();
        if (missing.Length == 0) return (rows, truncated);
        var counts = await documents.GroupBy(key).Where(group => missing.Contains(group.Key)).Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Key, group => group.Count, ct);
        var excess = rows.Count + missing.Length - MaxFacets;
        if (excess > 0)
        {
            var cut = rows.Where(row => !selected.Contains(row.Key)).Reverse().Take(excess).Select(row => row.Key).ToHashSet();
            rows.RemoveAll(row => cut.Contains(row.Key));
            truncated = true;
        }
        rows.AddRange(missing.Select(id => (id, counts.GetValueOrDefault(id))));
        return ([.. rows.OrderByDescending(row => row.Count)], truncated);
    }

    // A duplicate key compares the typed value its question keeps.
    private Expression<Func<BusinessFormRecord, bool>> Matches(Guid definitionId, FormDocumentRepetitionKey key)
    {
        var fieldId = key.FieldId;
        var values = dbContext.Set<BusinessFormRecordValue>().Where(value => value.DefinitionId == definitionId && value.FieldId == fieldId);
        switch (key.Type)
        {
            case "decimal":
                var number = decimal.Parse(key.Value, NumberStyles.Number, CultureInfo.InvariantCulture);
                return record => values.Any(value => value.RecordId == record.Id && value.DecimalValue == number);
            case "date":
                var date = DateOnly.ParseExact(key.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                return record => values.Any(value => value.RecordId == record.Id && value.DateValue == date);
            default:
                var text = key.Value;
                return record => values.Any(value => value.RecordId == record.Id && value.TextValue == text);
        }
    }
}
