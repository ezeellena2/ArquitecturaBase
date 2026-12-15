using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

/// <summary>
/// CC-D10 (AB-338): a load whose version is no longer conversed moves to the one that is. An answer follows by the identity of its
/// question, when the new version takes it as a proposal; a file, while its question is still a photo or a document. What is missing is
/// asked and the limits of the files are measured when the response is confirmed, with the person: here nobody is named, so an option
/// of a catalog is checked against the catalog, and a list of people is left to that capture.
/// </summary>
internal sealed class FormConversationMovePolicy(IFormEntryReader reader)
{
    public async Task<StructuredConversationVersionMove?> FindAsync(Guid definitionId, Guid versionId,
        IReadOnlyDictionary<string, string> answers, IReadOnlyCollection<Guid> fileFieldIds, CancellationToken ct)
    {
        if (await reader.FindConversationVersionAsync(definitionId, ct) is not { } next
            || (await reader.FindDefinitionAsync(definitionId, versionId, ct))?.Version is not { } previous) return null;
        var schema = FormDraftPolicy.Read<FormVersionSchema>(next.SchemaJson);
        var questions = schema.Questions.ToDictionary(question => question.FieldId);
        var previousSchema = FormDraftPolicy.Read<FormVersionSchema>(previous.SchemaJson);
        var previousFieldIds = previousSchema.Questions.Select(question => question.FieldId).ToHashSet();
        var moved = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var question in previousSchema.Questions)
            if (answers.TryGetValue(question.Key, out var answer) && questions.TryGetValue(question.FieldId, out var same)
                && same.Type != "group" && same.Repeated != true)
                moved[same.Key] = answer;
        var check = FormRecordAnswerPolicy.Check(schema, moved, await OffersAsync(schema, moved, ct), FormAnswerCheckMode.Proposal);
        // A calculation is in the answers and in the problems when its value was sent: what has a problem does not follow.
        var follow = check.Answers.Select(value => value.FieldId).Except(check.Problems.Select(problem => problem.FieldId))
            .Select(id => questions[id].Key).Where(moved.ContainsKey).ToDictionary(key => key, key => moved[key], StringComparer.Ordinal);
        // AB-365: with the type of its question in the version it moves to, which the capture compares.
        var files = fileFieldIds.Where(id => questions.TryGetValue(id, out var question) && question.Type is "photo" or "document")
            .ToDictionary(id => id, id => questions[id].Type);
        var newFieldIds = schema.Questions.Where(question => question.Type != "group" && question.Repeated != true
            && !previousFieldIds.Contains(question.FieldId)).Select(question => question.FieldId).ToArray();
        return new(next.VersionId, follow, files) { NewFieldIds = newFieldIds };
    }

    // What the check needs of each catalog question answered: which of the chosen options the catalog still has, active.
    private async Task<IReadOnlyList<StructuredFormCatalogOffer>> OffersAsync(FormVersionSchema schema, Dictionary<string, string> answers,
        CancellationToken ct)
    {
        var chosen = FormConversationCapturePolicy.Chosen(schema, answers).Chosen;
        if (chosen.Count == 0) return [];
        var asked = schema.Questions.Where(question => chosen.ContainsKey(question.FieldId)).ToArray();
        var sources = (await reader.ListCatalogSourcesAsync(asked.Select(question => question.Source!.Catalog!.Value).Distinct().ToArray(), ct))
            .Where(source => source.IsActive).ToDictionary(source => source.Id);
        var offers = new List<StructuredFormCatalogOffer>();
        foreach (var question in asked)
        {
            if (!sources.TryGetValue(question.Source!.Catalog!.Value, out var source)) continue;
            var ids = chosen[question.FieldId];
            var options = FormCatalogKindPolicy.HasItems(source.Kind)
                ? (await reader.ListSavedCatalogOptionsAsync(source.Id, ids, ct)).Where(item => item.IsActive).Select(item => item.Id)
                : ids;
            offers.Add(new(question.FieldId, question.Key, "", source.Id, source.Revision, source.Kind, "",
                options.Select(id => new StructuredFormCatalogOption(id, "", null)).ToArray()));
        }
        return offers;
    }
}
