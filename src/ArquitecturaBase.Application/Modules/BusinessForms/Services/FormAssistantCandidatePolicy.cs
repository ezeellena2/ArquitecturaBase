using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerProposals;
using ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

internal sealed class FormAssistantCandidatePolicy(IFormSelectionReader reader, IUserReader users,
    IPermissionService permissions, FormCatalogOptionsPolicy options, FormPresentationCulturePolicy presentation,
    FormConversationGuard? conversationGuard = null)
{
    private bool OffersConversation => conversationGuard?.Offered ?? true;

    public async Task<bool> IsActiveRecipientAsync(Guid recipientUserId, string culture, CancellationToken ct) =>
        recipientUserId != Guid.Empty && culture is "es" or "en" &&
        await users.FindByIdAsync(recipientUserId, ct) is { IsActive: true } user && user.Culture == culture;

    public async Task<bool> IsEligibleAsync(Guid recipientUserId, string culture, CancellationToken ct) =>
        recipientUserId != Guid.Empty && culture is "es" or "en" &&
        await users.FindByIdAsync(recipientUserId, ct) is { IsActive: true } user && user.Culture == culture &&
        await permissions.HasPermissionAsync(recipientUserId, BusinessFormsPermissions.RecordsCreate, ct);

    public async Task<Result<FormPreparedAssistantCandidates>> ListAsync(Guid recipientUserId, string recipientCulture, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!await IsEligibleAsync(recipientUserId, recipientCulture, ct)) return new FormPreparedAssistantCandidates([], true);
        var rows = await reader.ListAssistantAsync(ct);
        var candidates = rows.Take(100)
            .Where(row => !string.IsNullOrWhiteSpace(row.OfferWhen) && (row.SendsChannelForm || row.Converses && OffersConversation))
            .Select(row => (Row: row, Schema: FormDraftPolicy.Read<FormVersionSchema>(row.SchemaJson))).ToArray();
        var questions = candidates.SelectMany(candidate => candidate.Schema.Questions).Where(question => question.Source?.Catalog is not null).ToArray();
        var catalogIds = questions.Select(question => question.Source!.Catalog!.Value).Distinct().ToArray();
        var catalogs = catalogIds.Length == 0 ? [] : await reader.ListAssistantCatalogsAsync(catalogIds, ct);
        var batch = await options.PrepareBatchAsync(recipientUserId, questions, catalogs, ct);
        // A bounded discovery snapshot may authorize only its included references; absence requires completeness.
        var result = new List<FormPreparedAssistantCandidate>();
        foreach (var (row, schema) in candidates)
        {
            var prepared = await PrepareAsync(row, schema, recipientUserId, recipientCulture, ct, batch);
            if (prepared.IsFailure) continue;
            result.Add(prepared.Value);
        }
        return await IsEligibleAsync(recipientUserId, recipientCulture, ct)
            ? new FormPreparedAssistantCandidates(result, rows.Count <= 100) : new FormPreparedAssistantCandidates([], true);
    }

    public Task<Result<FormPreparedAssistantCandidate>> PrepareAsync(FormAssistantCandidateRow row, Guid recipient, string culture,
        CancellationToken ct, bool forSending = false) =>
        PrepareAsync(row, FormDraftPolicy.Read<FormVersionSchema>(row.SchemaJson), recipient, culture, ct, forSending: forSending);

    private async Task<Result<FormPreparedAssistantCandidate>> PrepareAsync(FormAssistantCandidateRow row, FormVersionSchema schema,
        Guid recipient, string culture, CancellationToken ct, FormAssistantCatalogBatch? batch = null, bool forSending = false)
    {
        if (forSending ? !row.SendsChannelForm : !row.SendsChannelForm && (!row.Converses || !OffersConversation))
            return FormRecordErrors.InvalidResponse;
        var allowLargeCatalogs = !forSending && row.Converses && OffersConversation;
        var prepared = await options.PrepareAsync(recipient, culture, schema, row.Culture, ct, inspectOnly: true, batch: batch,
            allowLargeCatalogs: allowLargeCatalogs);
        if (!prepared.CanSend) return FormRecordErrors.InvalidResponse;
        prepared = row.Presentation is { } source
            ? FormPresentationCulturePolicy.Prepare(row, source, culture, schema, prepared)
            : await presentation.PrepareAsync(row.DefinitionId, row.Culture, culture, row.NameJson, row.SubmitLabelJson, schema, prepared, ct);
        if (prepared.CanSend && prepared.Culture is { } effective && effective != culture)
            prepared = await options.PrepareAsync(recipient, effective, schema, row.Culture, ct, batch: batch,
                allowLargeCatalogs: allowLargeCatalogs);
        return Project(row, schema, FormCatalogOptionsPolicy.ValidatePrepared(prepared, schema, allowLargeCatalogs));
    }

    internal static Result<FormPreparedAssistantCandidate> Project(FormAssistantCandidateRow row, StructuredFormPreparationResponse prepared) =>
        prepared.CanSend ? Project(row, FormDraftPolicy.Read<FormVersionSchema>(row.SchemaJson), prepared) : FormRecordErrors.InvalidResponse;

    private static Result<FormPreparedAssistantCandidate> Project(FormAssistantCandidateRow row, FormVersionSchema schema,
        StructuredFormPreparationResponse prepared)
    {
        if (!prepared.CanSend) return FormRecordErrors.InvalidResponse;
        var questions = FormProposabilityPolicy.Proposable(schema).Select(FormAnswerTypeIndex.Question).ToArray();
        var form = new StructuredFormSelectionRow(row.DefinitionId, row.VersionId, row.VersionNumber, row.Prefix,
            FormDraftPolicy.Read<Dictionary<string, string>>(row.NameJson), row.QuestionCount,
            FormDraftPolicy.Read<Dictionary<string, string>>(row.SubmitLabelJson), schema.Questions.Any(field => field.Source?.Catalog is not null))
            { Icon = row.Icon, DefinitionRevision = row.DefinitionRevision, Converses = row.Converses, SendsChannelForm = row.SendsChannelForm };
        return new FormPreparedAssistantCandidate(form, row.DefinitionRevision, row.OfferWhen, row.Culture, questions, prepared.Catalogs, prepared.Culture!);
    }

    internal static string Text(IReadOnlyDictionary<string, string> texts, string culture, string original) =>
        Has(texts, culture) ? texts[culture] : texts[original];
    private static bool Has(IReadOnlyDictionary<string, string> texts, string culture) =>
        texts.TryGetValue(culture, out var value) && !string.IsNullOrWhiteSpace(value);
}
