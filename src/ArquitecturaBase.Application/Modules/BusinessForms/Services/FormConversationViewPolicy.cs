using System.Globalization;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

/// <summary>
/// CC8-A (AB-338): a load as a person who follows it reads it. The visible questions of its version, each with the value the server
/// makes of the answer (an option by its name, a calculation done), and how many required ones are filled. Nothing is saved and no
/// permission is asked here: the channel shows the values only to who reads responses.
/// </summary>
internal sealed class FormConversationViewPolicy(IFormEntryReader reader, FormEntryCatalogPolicy catalogs)
{
    public async Task<StructuredConversationView?> ViewAsync(StructuredConversationViewRequest request, CancellationToken ct)
    {
        if (await reader.FindDefinitionAsync(request.DefinitionId, request.VersionId, ct) is not { Version: { } version } definition) return null;
        var schema = FormDraftPolicy.Read<FormVersionSchema>(version.SchemaJson);
        // A strip only counts: the chosen options are taken as they are, without reading their catalogs.
        var offers = request.WithValues ? await OffersAsync(request, schema, ct) : Chosen(request, schema);
        var check = FormRecordAnswerPolicy.Check(schema, request.Answers, offers, FormAnswerCheckMode.Proposal);
        var questions = new List<StructuredConversationViewQuestion>();
        var required = 0;
        var filled = 0;
        for (var index = 0; index < schema.Questions.Count; index++)
        {
            var question = schema.Questions[index];
            if (question.Type == "group" || question.Repeated == true) continue;
            // CO1-A: a hidden question is neither asked nor counted.
            if (question.ShowWhen is { } showWhen && !FormRecordAnswerPolicy.Shown(showWhen, check.Answers)) continue;
            var file = question.Type is "photo" or "document";
            var answer = file ? null : check.Answers.FirstOrDefault(value => value.FieldId == question.FieldId);
            if (question.Required && question.Calculation is null)
            {
                required++;
                var complete = file
                    ? request.FileCounts.GetValueOrDefault(question.FieldId) >= Math.Max(1, question.Files?.MinFiles ?? 1)
                    : answer is not null && (question.Type != "multiChoice" || answer.ChoiceIds is { Length: > 0 });
                if (complete) filled++;
            }
            if (!request.WithValues) continue;
            questions.Add(new(question.FieldId, question.Key, question.Type, FormRecordPresentationPolicy.Text(question.Label, request.Culture),
                answer is null ? null : Present(question, answer, offers, request.Culture), Section(schema, index, request.Culture),
                question.Source?.Default is { } start && request.Answers.GetValueOrDefault(question.Key) == start.ToString("D")
                    && (request.DefaultFieldIds is null || request.DefaultFieldIds.Contains(question.FieldId))));
        }
        var name = FormDraftPolicy.Read<Dictionary<string, string>>(version.NameJson);
        return new(StructuredFormTitle.With(definition.Icon, FormRecordPresentationPolicy.Text(name, request.Culture)), filled, required, questions);
    }

    // The section a question is in: the last title that starts at or before it.
    private static string? Section(FormVersionSchema schema, int index, string culture) =>
        schema.Sections?.Where(section => section.Start <= index).OrderBy(section => section.Start).LastOrDefault() is { } section
            ? FormRecordPresentationPolicy.Text(section.Title, culture) : null;

    private static List<StructuredFormCatalogOffer> Chosen(StructuredConversationViewRequest request, FormVersionSchema schema)
    {
        var chosen = FormConversationCapturePolicy.Chosen(schema, request.Answers).Chosen;
        return [.. schema.Questions.Where(question => chosen.ContainsKey(question.FieldId)).Select(question => new StructuredFormCatalogOffer(
            question.FieldId, question.Key, "", question.Source!.Catalog!.Value, 0, "", "",
            chosen[question.FieldId].Select(id => new StructuredFormCatalogOption(id, "", null)).ToArray()))];
    }

    // What the check needs of each catalog question answered, with the chosen options as they are now, also the ones turned off: the
    // person chose them and the confirmation says whether they are still offered. People are only read with their filters.
    private async Task<IReadOnlyList<StructuredFormCatalogOffer>> OffersAsync(StructuredConversationViewRequest request,
        FormVersionSchema schema, CancellationToken ct)
    {
        var chosen = FormConversationCapturePolicy.Chosen(schema, request.Answers).Chosen;
        if (chosen.Count == 0) return [];
        var asked = schema.Questions.Where(question => chosen.ContainsKey(question.FieldId)).ToArray();
        var sources = (await reader.ListCatalogSourcesAsync(asked.Select(question => question.Source!.Catalog!.Value).Distinct().ToArray(), ct))
            .ToDictionary(source => source.Id);
        // One read for the chosen options of every catalog of items, not one per question.
        var saved = (await reader.ListSavedOptionsAsync([.. asked.Where(question => sources.TryGetValue(question.Source!.Catalog!.Value, out var source)
                    && FormCatalogKindPolicy.HasItems(source.Kind)).SelectMany(question => chosen[question.FieldId]).Distinct()], ct))
            .ToLookup(item => item.CatalogId);
        var offers = new List<StructuredFormCatalogOffer>();
        foreach (var question in asked)
        {
            if (!sources.TryGetValue(question.Source!.Catalog!.Value, out var source)) continue;
            var ids = chosen[question.FieldId];
            if (!FormCatalogKindPolicy.HasItems(source.Kind))
            {
                var offered = await catalogs.OffersAsync(request.ActorUserId, schema,
                    new Dictionary<Guid, IReadOnlyList<Guid>> { [question.FieldId] = ids }, request.Culture, request.Culture, ct);
                if (offered.IsSuccess) offers.AddRange(offered.Value);
                continue;
            }
            var options = saved[source.Id].Where(item => ids.Contains(item.Id))
                .Select(item => new StructuredFormCatalogOption(item.Id, item.TextFor(request.Culture), null, Value: item.Value)).ToArray();
            offers.Add(new(question.FieldId, question.Key, "", source.Id, source.Revision, source.Kind, "", options));
        }
        return offers;
    }

    // The same shapes a saved response reads with.
    private static object? Present(CanonicalFormField question, FormRecordAnswer answer, IReadOnlyList<StructuredFormCatalogOffer> offers,
        string culture)
    {
        StructuredRecordChoiceValue? Choice(Guid id)
        {
            var text = question.Source?.Catalog is null
                ? question.Options?.FirstOrDefault(option => option.ChoiceId == id) is { } own
                    ? FormRecordPresentationPolicy.Text(own.Label, culture) : null
                : offers.FirstOrDefault(offer => offer.FieldId == question.FieldId)?.Options.FirstOrDefault(option => option.Id == id)?.Text;
            return text is null ? null : new(id.ToString("D"), text);
        }
        return answer.Type switch
        {
            "shortText" or "longText" => answer.Text,
            "decimal" => answer.Decimal?.ToString("0.############################", CultureInfo.InvariantCulture),
            "date" => answer.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "boolean" => answer.Boolean,
            "choice" => answer.ChoiceId is { } choice ? Choice(choice) : null,
            "multiChoice" => answer.ChoiceIds?.Select(Choice).OfType<StructuredRecordChoiceValue>().ToArray(),
            "location" => answer.Location,
            _ => null,
        };
    }
}
