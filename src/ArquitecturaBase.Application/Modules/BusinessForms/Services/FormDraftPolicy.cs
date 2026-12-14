using System.Collections.ObjectModel;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;
internal static class FormDraftPolicy
{
    internal static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web);
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);
    public static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, JsonOptions) ?? throw new InvalidOperationException("The stored form data is invalid.");
    public static SaveFormDraftRequest Normalize(SaveFormDraftRequest request, bool supplyMissingSubmitLabel = true) => request with
    {
        Name = NormalizeName(request.Name)!, Prefix = request.Prefix.Trim().ToUpperInvariant(),
        OfferWhen = string.IsNullOrWhiteSpace(request.OfferWhen) ? null : request.OfferWhen.Trim(),
        Draft = request.Draft with
        {
            SubmitLabel = request.Draft.SubmitLabel is { } submitLabel ? Sort(submitLabel)
                : supplyMissingSubmitLabel ? Sort(new Dictionary<string, string> { [request.Draft.Culture] = request.Draft.Culture == "en" ? "Submit" : "Enviar" }) : null,
            Fields = request.Draft.Fields.Select(field => field with
            {
                Label = Sort(field.Label),
                Help = field.Help is null ? null : SortNullable(field.Help),
                MaxLength = field.MaxLength ?? (field.Type == "shortText" ? 80 : field.Type == "longText" ? 600 : null),
                Options = field.Options?.Select(option => option with { Label = Sort(option.Label) }).ToArray(),
                Source = field.Source is null ? null : field.Source with
                { Match = field.Source.Match is { Count: > 0 } matches ? matches.OrderBy(match => match.FieldId).ToArray() : null },
                Repeated = field.Repeated == true ? true : null,
                // IV2-A: the texts of a toggle go in order, so a bound question compares by its bytes.
                Toggles = field.Toggles?.Select(toggle => toggle with { Label = Sort(toggle.Label), Help = Sort(toggle.Help) }).ToArray(),
            }).ToArray(),
            // Without titles there is no list, so a draft without them keeps its bytes.
            Sections = request.Draft.Sections is { Count: > 0 } sections ? sections.Select(section => section with { Title = Sort(section.Title) }).ToArray() : null,
            // «Sólo en la app» is true; completing it also by a channel is the default and is omitted.
            AppOnly = request.Draft.AppOnly == true ? true : null,
            ChannelModes = FormChannelModePolicy.Contract(FormChannelModePolicy.Parse(request.Draft.ChannelModes)),
            DocumentReading = NormalizeReading(request.Draft.DocumentReading),
        },
    };
    // DOC1: «Cómo reconocerlo» goes trimmed and a catalog field in its canonical form, so a check compares the reading by its bytes.
    // Off, without a text and without lookups, it is no reading at all and is omitted.
    private static FormDocumentReading? NormalizeReading(FormDocumentReading? reading)
    {
        if (reading is null) return null;
        var recognition = reading.Recognition?.Trim() ?? "";
        var lookups = (reading.Lookups ?? []).Select(lookup => lookup with
            { Field = Guid.TryParseExact(lookup.Field, "D", out var field) ? field.ToString("D") : lookup.Field }).ToArray();
        return !reading.Enabled && recognition.Length == 0 && lookups.Length == 0 ? null : new(reading.Enabled, recognition, lookups);
    }
    public static IReadOnlyDictionary<string, string>? NormalizeName(IReadOnlyDictionary<string, string>? values) => values is null ? null :
        new ReadOnlyDictionary<string, string>(new SortedDictionary<string, string>(values.ToDictionary(pair => pair.Key, pair => pair.Value?.Trim()!), StringComparer.Ordinal));
    public static bool SameNames(string storedNameJson, IReadOnlyDictionary<string, string> requestedName)
    {
        var stored = Read<Dictionary<string, string>>(storedNameJson);
        if (stored.Count != requestedName.Count) return false;
        foreach (var (culture, text) in requestedName)
            if (!stored.TryGetValue(culture, out var existing) || !string.Equals(existing, text, StringComparison.Ordinal))
                return false;
        return true;
    }
    private static ReadOnlyDictionary<string, string> Sort(IReadOnlyDictionary<string, string> values) =>
        new ReadOnlyDictionary<string, string>(new SortedDictionary<string, string>(values.ToDictionary(pair => pair.Key, pair => string.IsNullOrWhiteSpace(pair.Value) ? "" : pair.Value), StringComparer.Ordinal));
    private static ReadOnlyDictionary<string, string?> SortNullable(IReadOnlyDictionary<string, string?> values) =>
        new ReadOnlyDictionary<string, string?>(new SortedDictionary<string, string?>(values.ToDictionary(pair => pair.Key, pair => string.IsNullOrWhiteSpace(pair.Value) ? null : pair.Value), StringComparer.Ordinal));
    public static FormDefinitionResponse Definition(BusinessFormDefinition value) => Definition(value.Id, value.NameJson, value.Prefix,
        value.PrefixLocked, value.Revision, value.Culture, value.SubmitLabelJson, value.SchemaJson, value.OfferWhen, value.AppOnly, value.DocumentReadingJson, value.ChannelModes) with
        { Standard = FormStandardPolicy.Response(value.StandardKey, value.StandardVersion, value.StandardBindingsJson) };
    public static FormDefinitionResponse Definition(Guid id, string nameJson, string prefix, bool prefixLocked, long revision,
        string culture, string submitLabelJson, string schemaJson, string? offerWhen = null, bool appOnly = false, string? documentReadingJson = null,
        FormChannelModes? channelModes = null) =>
        new(id, Read<Dictionary<string, string>>(nameJson), prefix, prefixLocked, revision,
            Draft(culture, Read<Dictionary<string, string>>(submitLabelJson), Read<FormQuestionSchema>(schemaJson), appOnly, documentReadingJson,
                channelModes), offerWhen);
    private static FormDraftResponse Draft(string culture, IReadOnlyDictionary<string, string> submitLabel, FormQuestionSchema schema, bool appOnly,
        string? documentReadingJson, FormChannelModes? channelModes) => new(1, culture, submitLabel, schema.Fields, schema.Sections, appOnly ? true : null,
            documentReadingJson is null ? null : Read<FormDocumentReading>(documentReadingJson), appOnly ? null : FormChannelModePolicy.Contract(channelModes));
    public static Result<FormDraftResolution> Resolve(SaveFormDraftRequest request, BusinessFormDefinition? existing,
        FormRetiredIdentities existingRetiredIdentities)
    {
        var draft = request.Draft;
        var oldFields = existing is null ? Array.Empty<CanonicalFormField>() : Read<FormQuestionSchema>(existing.SchemaJson).Fields.ToArray();
        if (existing is not null && LostTranslations(Read<Dictionary<string, string>>(existing.NameJson), request.Name))
            return FieldErrors.On(FormDefinitionErrors.TranslationsWouldBeLost, "name");
        if (existing is not null && draft.Culture != existing.Culture) return FieldErrors.On(FormDefinitionErrors.ContentInvalid, "draft.culture");
        if (draft.SubmitLabel is not { } submit)
            return FieldErrors.On(FormDefinitionErrors.TranslationsWouldBeLost, "draft.submitLabel");
        if (existing is not null && LostTranslations(Read<Dictionary<string, string>>(existing.SubmitLabelJson), submit))
            return FieldErrors.On(FormDefinitionErrors.TranslationsWouldBeLost, "draft.submitLabel");
        var oldById = oldFields.ToDictionary(x => x.FieldId);
        var usedOld = new HashSet<Guid>(); var currentFieldIds = new HashSet<Guid>(); var currentChoiceIds = new HashSet<Guid>();
        var retiredFields = new HashSet<Guid>(); var retiredChoices = new HashSet<Guid>();
        var existingRetiredFields = existingRetiredIdentities.Fields.ToHashSet();
        var existingRetiredChoices = existingRetiredIdentities.Choices.ToHashSet();
        var fields = new List<CanonicalFormField>(); var fieldMap = new List<FormFieldIdentityMap>(); var choiceMap = new List<FormChoiceIdentityMap>();
        for (var i = 0; i < draft.Fields.Count; i++)
        {
            var input = draft.Fields[i]; var path = $"draft.fields[{i}]";
            CanonicalFormField? prior = null;
            var sourceId = input.FieldId ?? input.ReplacesFieldId;
            if (sourceId.HasValue)
            {
                if (existingRetiredFields.Contains(sourceId.Value)) return FormDraftErrors.IdentityRetired;
                if (!oldById.TryGetValue(sourceId.Value, out prior) || !usedOld.Add(sourceId.Value)) return FieldErrors.On(FormDraftErrors.IdentityInvalid, path + (input.FieldId.HasValue ? ".fieldId" : ".replacesFieldId"));
                if (input.FieldId.HasValue && input.Type != prior.Type)
                    return FieldErrors.On(FormDraftErrors.QuestionConfigurationInvalid, path + ".type");
                if (input.FieldId.HasValue && input.Source?.Catalog != prior.Source?.Catalog)
                    return FieldErrors.On(FormDraftErrors.QuestionConfigurationInvalid, path + ".source.catalog");
                // Entering or leaving the block of rows is another question, like changing the type (RG6-A).
                if (input.FieldId.HasValue && (input.Repeated ?? false) != (prior.Repeated ?? false))
                    return FieldErrors.On(FormDraftErrors.QuestionConfigurationInvalid, path + ".repeated");
                if (input.ReplacesFieldId.HasValue && input.Type == prior.Type && input.Source?.Catalog == prior.Source?.Catalog
                    && (input.Repeated ?? false) == (prior.Repeated ?? false))
                    return FieldErrors.On(FormDraftErrors.QuestionConfigurationInvalid, path + ".type");
                if (LostTranslations(prior.Label, input.Label)) return FieldErrors.On(FormDefinitionErrors.TranslationsWouldBeLost, path + ".label");
                if (prior.Help is not null && prior.Help.Keys.Any(key => input.Help is null || !input.Help.ContainsKey(key)))
                    return FieldErrors.On(FormDefinitionErrors.TranslationsWouldBeLost, path + ".help");
            }
            var fieldId = input.FieldId ?? FormQuestionIdentity.Create(TypeOf(input.Type)).Value.FieldId;
            currentFieldIds.Add(fieldId);
            var key = input.FieldId.HasValue ? prior!.Key : "field_" + fieldId.ToString("N");
            List<CanonicalFormChoice>? options = input.Type is ("choice" or "multiChoice") && input.Source is null ? [] : null;
            if (options is not null)
            {
                var previousOptions = input.FieldId.HasValue ? (prior!.Options ?? []).ToDictionary(x => x.ChoiceId) : [];
                for (var j = 0; j < input.Options!.Count; j++)
                {
                    var option = input.Options[j]; var optionPath = path + $".options[{j}]";
                    if (option.ChoiceId is { } oldId)
                    {
                        if (existingRetiredChoices.Contains(oldId)) return FormDraftErrors.IdentityRetired;
                        if (!previousOptions.TryGetValue(oldId, out var oldOption) || currentChoiceIds.Contains(oldId))
                            return FieldErrors.On(FormDraftErrors.IdentityInvalid, optionPath + ".choiceId");
                        if (LostTranslations(oldOption.Label, option.Label)) return FieldErrors.On(FormDefinitionErrors.TranslationsWouldBeLost, optionPath + ".label");
                    }
                    var choiceId = option.ChoiceId ?? FormChoiceIdentity.Create(fieldId).Value.ChoiceId;
                    currentChoiceIds.Add(choiceId); options.Add(new(choiceId, option.Label));
                    choiceMap.Add(new(input.LocalId, option.LocalId, fieldId, choiceId));
                }
            }
            var help = input.Help?.Where(pair => !string.IsNullOrWhiteSpace(pair.Value)).ToDictionary(pair => pair.Key, pair => pair.Value!, StringComparer.Ordinal);
            fields.Add(new(fieldId, key, input.Type, input.Label, help is { Count: > 0 } ? help : null, input.Required, input.MaxLength,
                options?.AsReadOnly(), input.Source, input.Files, input.Selection, input.Rows, input.Repeated, input.Calculation, input.ShowWhen, input.Toggles,
                input.Validation, input.Receives));
            fieldMap.Add(new(input.LocalId, fieldId, key, input.ReplacesFieldId));
        }
        NameAnsweredQuestions(draft.Fields, fields, currentFieldIds);
        NameConditions(draft.Fields, fields, currentFieldIds, choiceMap);
        retiredFields.UnionWith(oldFields.Where(field => !currentFieldIds.Contains(field.FieldId)).Select(field => field.FieldId));
        retiredChoices.UnionWith(oldFields.SelectMany(field => field.Options ?? []).Where(option => !currentChoiceIds.Contains(option.ChoiceId)).Select(option => option.ChoiceId));
        return new FormDraftResolution(new(1, draft.Culture, submit, fields.AsReadOnly(), draft.Sections, draft.AppOnly,
                NameReadQuestions(draft.Fields, fields, currentFieldIds, draft.DocumentReading), draft.ChannelModes), new(fieldMap.AsReadOnly(), choiceMap.AsReadOnly()),
            new(retiredFields.Except(existingRetiredFields).Order().ToArray(), retiredChoices.Except(existingRetiredChoices).Order().ToArray()));
    }
    // A filter by another answer may name a new question by its LocalId: sealed, it names it by the FieldId just assigned. A name
    // that is no question of the draft stays as it is, and checking the publication blocks it.
    private static void NameAnsweredQuestions(IReadOnlyList<FormFieldInput> inputs, List<CanonicalFormField> fields, HashSet<Guid> fieldIds)
    {
        var assigned = new Dictionary<Guid, Guid>();
        for (var i = 0; i < inputs.Count; i++)
            if (inputs[i].FieldId is null && Guid.TryParse(inputs[i].LocalId, out var local) && !fieldIds.Contains(local)) assigned.TryAdd(local, fields[i].FieldId);
        for (var i = 0; i < fields.Count; i++)
            if (fields[i].Source is { Match: { } matches } source && matches.Any(match => match.QuestionId is { } name && assigned.ContainsKey(name)))
                fields[i] = fields[i] with { Source = source with { Match = matches.Select(match => match.QuestionId is { } name
                    && assigned.TryGetValue(name, out var fieldId) ? match with { QuestionId = fieldId } : match).ToArray() } };
        // The operands of a calculation (CA1-A) are named the same way.
        for (var i = 0; i < fields.Count; i++)
            if (fields[i].Calculation is { } calculation && calculation.Operands.Any(assigned.ContainsKey))
                fields[i] = fields[i] with { Calculation = calculation with { Operands = calculation.Operands
                    .Select(operand => assigned.TryGetValue(operand, out var fieldId) ? fieldId : operand).ToArray() } };
    }
    // DOC1: a lookup of the reading names its questions like a filter: a new one by its LocalId, sealed by the FieldId just assigned.
    private static FormDocumentReading? NameReadQuestions(IReadOnlyList<FormFieldInput> inputs, List<CanonicalFormField> fields, HashSet<Guid> fieldIds,
        FormDocumentReading? reading)
    {
        if (reading is null) return null;
        var assigned = new Dictionary<Guid, Guid>();
        for (var i = 0; i < inputs.Count; i++)
            if (inputs[i].FieldId is null && Guid.TryParse(inputs[i].LocalId, out var local) && !fieldIds.Contains(local)) assigned.TryAdd(local, fields[i].FieldId);
        return reading with { Lookups = reading.Lookups.Select(lookup => lookup with
        {
            QuestionId = assigned.GetValueOrDefault(lookup.QuestionId, lookup.QuestionId),
            SourceQuestionId = assigned.GetValueOrDefault(lookup.SourceQuestionId, lookup.SourceQuestionId),
        }).ToArray() };
    }
    // CO1-A: a condition names its question like a filter, and the new options of that question by their LocalId.
    private static void NameConditions(IReadOnlyList<FormFieldInput> inputs, List<CanonicalFormField> fields, HashSet<Guid> fieldIds,
        List<FormChoiceIdentityMap> choices)
    {
        var assigned = new Dictionary<Guid, Guid>();
        for (var i = 0; i < inputs.Count; i++)
            if (inputs[i].FieldId is null && Guid.TryParse(inputs[i].LocalId, out var local) && !fieldIds.Contains(local)) assigned.TryAdd(local, fields[i].FieldId);
        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i].ShowWhen is not { } showWhen) continue;
            var questionId = assigned.GetValueOrDefault(showWhen.QuestionId, showWhen.QuestionId);
            var options = choices.Where(choice => choice.FieldId == questionId).ToDictionary(choice => choice.LocalId, choice => choice.ChoiceId, StringComparer.Ordinal);
            fields[i] = fields[i] with { ShowWhen = new(questionId, showWhen.Values
                .Select(value => options.TryGetValue(value, out var choiceId) ? choiceId.ToString("D") : value).ToArray()) };
        }
    }
    // The block of rows is not a question: its questions are ("10, cinco en el bloque").
    public static int QuestionCount(IEnumerable<CanonicalFormField> fields) => fields.Count(field => field.Type != "group");
    private static bool LostTranslations(IReadOnlyDictionary<string, string> previous, IReadOnlyDictionary<string, string> current) => previous.Any(pair => !string.IsNullOrWhiteSpace(pair.Value) && !current.ContainsKey(pair.Key));
    private static FormQuestionType TypeOf(string type) => type switch
    {
        "shortText" => FormQuestionType.ShortText, "longText" => FormQuestionType.LongText, "decimal" => FormQuestionType.Number,
        "photo" => FormQuestionType.Photo, "document" => FormQuestionType.Document, "group" => FormQuestionType.Group,
        "date" => FormQuestionType.Date, "boolean" => FormQuestionType.Boolean, "choice" => FormQuestionType.Choice, "multiChoice" => FormQuestionType.MultiChoice,
        "location" => FormQuestionType.Location,
        _ => throw new InvalidOperationException("The validated field type is unsupported."),
    };
}
