using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

/// <summary>Reads the choices needed to show a response in the shape of its own form.</summary>
internal sealed class FormResponseEntryCatalogPolicy(FormEntryCatalogPolicy entries, FormCatalogOptionsPolicy options,
    IFormEntryManualCatalogReader reader)
{
    public async Task<(IReadOnlyDictionary<Guid, FormEntryCatalogResponse> Catalogs, IReadOnlyList<FormEntryCorrectionAnswer> Answers)> DescribeAsync(
        Guid person, FormVersionSchema version, FormVersionSchema recorded, IReadOnlyList<FormEntryCorrectionAnswer> answers,
        string culture, CancellationToken ct)
    {
        var sources = await entries.LoadSourcesAsync(version, recorded, ct);
        var recipientFilters = await entries.LoadRecipientFiltersAsync(version, person, sources, ct);
        List<CatalogQuestion> questions = [];
        List<FormEntryManualOptionProbe> probes = [];
        foreach (var question in version.Questions)
        {
            if (question.Source?.Catalog is not { } catalogId) continue;
            var catalog = sources.GetValueOrDefault(catalogId);
            var source = await options.ResolveAsync(person, question, catalog, null, ct, recipientFilters: recipientFilters);
            var group = FormEntryCatalogPolicy.DescribeGroup(FormEntryCatalogPolicy.GroupField(question.Source.GroupBy, catalog), culture);
            questions.Add(new(question, source, group));
            if (source.Catalog is { Kind: "Manual" } manual)
            {
                var presentationSources = FormCatalogOptionsPolicy.PresentationFields(source)
                    .Where(field => field.IsActive && field.SourceCatalogId is not null)
                    .Select(field => new FormEntryManualPresentationSource(field.Id, field.SourceCatalogId!.Value)).ToArray();
                probes.Add(new(question.FieldId, manual.Id, source.Containment, question.Selection?.MinSelected ?? 0,
                    question.Source.Default, presentationSources));
            }
        }

        var (saved, groupFields) = SavedGroups(recorded, answers, sources);
        var batch = await reader.FindAsync(probes, saved, ct);
        var choices = batch.Options.ToDictionary(choice => choice.FieldId);
        var catalogs = new Dictionary<Guid, FormEntryCatalogResponse>(questions.Count);
        foreach (var question in questions)
        {
            var fieldId = question.Question.FieldId;
            catalogs.Add(fieldId, choices.TryGetValue(fieldId, out var choice)
                ? DescribeManual(question, choice, culture)
                : await entries.DescribeResolvedAsync(person, question.Question, question.Source, question.Group, culture, ct));
        }
        if (batch.SavedGroups.Count == 0) return (catalogs, answers);

        var groups = batch.SavedGroups.ToDictionary(row => (row.FieldId, row.ItemId), row =>
            FormCatalogGroupPolicy.Present(groupFields[row.FieldId], [new FormEntryGroupRow(row.GroupValue, 1)],
                row.GroupSourceItem is { } label ? [label] : [], culture).Single());
        return (catalogs, answers.Select(answer => WithGroup(answer, groups)).ToArray());
    }

    private static FormEntryCatalogResponse DescribeManual(CatalogQuestion question, FormEntryManualOptionRow choice, string culture)
    {
        if (FormEntryCatalogPolicy.DescribeAvailability(question.Question, choice.CappedCount) is { } issue) return issue;
        var option = choice.Option is { } item ? FormEntryCatalogPolicy.Present(FormCatalogOptionsPolicy.ManualOption(question.Source,
            item, choice.PresentationItems.ToDictionary(label => label.Id, label => label.ToLabel()), culture)) : null;
        return new(choice.CappedCount == 1 ? option : null, null, null)
        {
            Default = choice.CappedCount > 1 ? option : null,
            GroupBy = question.Group,
        };
    }

    private static (IReadOnlyList<FormEntrySavedGroupProbe>, IReadOnlyDictionary<Guid, BusinessFormCatalogField>) SavedGroups(
        FormVersionSchema schema, IReadOnlyList<FormEntryCorrectionAnswer> answers, IReadOnlyDictionary<Guid, FormCatalogSourceRow> sources)
    {
        var selected = answers.Concat(answers.SelectMany(answer => answer.Rows ?? []).SelectMany(row => row))
            .Where(answer => answer.Options is [_]).ToLookup(answer => answer.FieldId, answer => answer.Options![0].Id);
        List<FormEntrySavedGroupProbe> requests = [];
        var fields = new Dictionary<Guid, BusinessFormCatalogField>();
        foreach (var question in schema.Questions)
        {
            if (question.Source is not { Catalog: { } catalogId, GroupBy: { } groupId } || !selected.Contains(question.FieldId)
                || FormEntryCatalogPolicy.GroupField(groupId, sources.GetValueOrDefault(catalogId)) is not { } field) continue;
            requests.Add(new(question.FieldId, catalogId, groupId, field.Type == "catalog" ? field.SourceCatalogId : null,
                selected[question.FieldId].Distinct().ToArray()));
            fields.Add(question.FieldId, field);
        }
        return (requests, fields);
    }

    private static FormEntryCorrectionAnswer WithGroup(FormEntryCorrectionAnswer answer,
        IReadOnlyDictionary<(Guid FieldId, Guid ItemId), FormEntryGroupResponse> groups)
    {
        if (answer.Rows is { } rows)
            return answer with { Rows = rows.Select(row => (IReadOnlyList<FormEntryCorrectionAnswer>)row
                .Select(item => WithGroup(item, groups)).ToArray()).ToArray() };
        return answer.Options is [var option] && groups.TryGetValue((answer.FieldId, option.Id), out var group)
            ? answer with { Group = group } : answer;
    }

    private sealed record CatalogQuestion(CanonicalFormField Question, FormCatalogQuestionSource Source, FormEntryGroupByResponse? Group);
}
