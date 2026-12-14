using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
using FluentValidation;
namespace ArquitecturaBase.Application.Modules.BusinessForms.Validation;
internal sealed partial class SaveFormDraftRequestValidator : AbstractValidator<SaveFormDraftRequest>
{
    public SaveFormDraftRequestValidator()
    {
        RuleFor(x => x).Custom((request, context) =>
        {
            void Fail(string path) => context.AddFailure(path, ErrorMessages.Get(FormDefinitionErrors.ContentInvalid.Code));
            void Refuse(string path, Error error) => context.AddFailure(path, ErrorMessages.Get(error.Code));
            if (request.RequestId == Guid.Empty) Fail("requestId");

            if (request.Prefix is null || !PrefixPattern().IsMatch(request.Prefix)) Fail("prefix");
            if (request.ExpectedRevision is < 1 or > 9007199254740991) Fail("expectedRevision");
            if (request.OfferWhen?.Trim() is { } offerWhen && (offerWhen.Length > 1000 || !StorableText.IsStorable(offerWhen)
                || !IsStorableText(offerWhen, allowLineBreaks: true, requireVisible: !string.IsNullOrWhiteSpace(offerWhen)))) Fail("offerWhen");
            var draft = request.Draft;
            if (draft is null) { Fail("draft"); return; }
            if (draft.Format != 1) Fail("draft.format");
            if (draft.ChannelModes is { } modes && (draft.AppOnly == true || !FormChannelModePolicy.Valid(modes)))
                Refuse("draft.channelModes", FormDraftErrors.ChannelModesInvalid);
            if (draft.Culture is not ("es" or "en")) { Fail("draft.culture"); return; }
            CheckText(request.Name, draft.Culture, 120, "name", Fail, true);
            if (draft.SubmitLabel is not null) CheckText(draft.SubmitLabel, draft.Culture, 160, "draft.submitLabel", Fail);
            if (draft.Fields is null || draft.Fields.Count(field => field?.Type != "group") > 40 || draft.Fields.Count > 41) { Fail("draft.fields"); return; }
            var locals = new HashSet<string>(StringComparer.Ordinal);
            // One block: its questions are the run of Repeated ones right after it.
            var block = Enumerable.Range(0, draft.Fields.Count).FirstOrDefault(index => draft.Fields[index]?.Type == "group", -1);
            var rowsEnd = block + 1;
            while (block >= 0 && rowsEnd < draft.Fields.Count && draft.Fields[rowsEnd]?.Repeated == true) rowsEnd++;
            for (var i = 0; i < draft.Fields.Count; i++)
            {
                var field = draft.Fields[i]; var path = $"draft.fields[{i}]";
                if (field is null) { Fail(path); continue; }
                if (field.LocalId is null || !LocalPattern().IsMatch(field.LocalId) || !locals.Add(field.LocalId)) Fail(path + ".localId");
                if (field.Type is not ("shortText" or "longText" or "decimal" or "date" or "boolean" or "choice" or "multiChoice" or "photo" or "document" or "group" or "location")
                    || (field.Type == "group" && i != block)) Fail(path + ".type");
                if (field.Repeated == true && (block < 0 || i <= block || i >= rowsEnd
                    || field.Type is not ("shortText" or "longText" or "decimal" or "date" or "boolean" or "choice"))) Fail(path + ".repeated");
                if (field.Type == "group"
                    ? field.Rows is not { MinRows: >= 0 and <= 100, MaxRows: >= 1 and <= 100 } rows
                        || rows.MinRows > rows.MaxRows || field.Required != (rows.MinRows > 0)
                    : field.Rows is not null) Fail(path + ".rows");
                if (field.FieldId == Guid.Empty || field.ReplacesFieldId == Guid.Empty || (field.FieldId.HasValue && field.ReplacesFieldId.HasValue)) Fail(path + ".fieldId");
                CheckText(field.Label, draft.Culture, 160, path + ".label", Fail);
                if (field.Help is not null)
                    foreach (var (language, text) in field.Help)
                        if (language is not ("es" or "en") || (text is not null && (StringInfo.ParseCombiningCharacters(text).Length > 1000
                            || !IsStorableText(text, allowLineBreaks: true, requireVisible: !string.IsNullOrWhiteSpace(text))))) Fail(path + ".help." + language);
                var fileType = field.Type is "photo" or "document";
                if (fileType ? field.Files is not { MinFiles: >= 0 and <= 10, MaxFiles: >= 1 and <= 10 } files
                    || files.MinFiles > files.MaxFiles || field.Required != (files.MinFiles > 0)
                    || (field.Type == "photo" ? files.PhotoSource is not ("cameraOrGallery" or "camera") : files.PhotoSource is not null)
                    : field.Files is not null) Fail(path + ".files");
                if (field.Type == "multiChoice"
                    ? field.Selection is not { MinSelected: >= 0 and <= 20, MaxSelected: >= 1 and <= 20 } selection
                        || selection.MinSelected > selection.MaxSelected || field.Required != (selection.MinSelected > 0)
                        || field.Source is null && field.Options is { } ownOptions && selection.MinSelected > ownOptions.Count
                    : field.Selection is not null) Fail(path + ".selection");
                if (field.Calculation is { } calculation && !HasValidShape(calculation, field)) Fail(path + ".calculation");
                if (field.ShowWhen is { } showWhen && !HasValidShape(showWhen, field)) Fail(path + ".showWhen");
                if (field.Toggles is { } toggles && !HasValidShape(toggles)) Fail(path + ".toggles");
                // DOC1: a fixed validation is of a short text; whether its standard declares it is checked when saving (FormStandardPolicy).
                if (field.Validation is not null && (field.Type != "shortText" || !FormQuestionValidation.IsKnown(field.Validation))) Fail(path + ".validation");
                var textType = field.Type is "shortText" or "longText";
                if ((textType && field.MaxLength is < 1 or > 10000) || (!textType && field.MaxLength.HasValue)) Fail(path + ".maxLength");
                if (field.Type is not ("choice" or "multiChoice"))
                {
                    if (field.Options is not null) Fail(path + ".options");
                    if (field.Source is not null) Fail(path + ".source.catalog");
                    continue;
                }
                if (field.Source is not null)
                {
                    if (field.Source.Catalog is not { } catalogId || catalogId == Guid.Empty) Fail(path + ".source.catalog");
                    if (field.Options is not null) Fail(path + ".options");
                    if (!Services.FormCatalogMatchPolicy.HasValidShape(field.Source.Match)) Fail(path + ".source.match");
                    if (!Services.FormCatalogPresentationPolicy.HasValidShape(field.Source.Presentation)) Fail(path + ".source.presentation");
                    // LD1-A: the field to choose first is a catalog field; a multiple choice does not have it.
                    if (field.Source.GroupBy == Guid.Empty || (field.Source.GroupBy is not null && field.Type == "multiChoice")) Fail(path + ".source.groupBy");
                    // IV1-A: the option a new answer starts with is one, so only a question of choosing one has it.
                    if (field.Source.Default == Guid.Empty || (field.Source.Default is not null && field.Type == "multiChoice")) Fail(path + ".source.default");
                    continue;
                }
                if (field.Options is null || field.Options.Count < 1 || field.Options.Count > (field.Type == "multiChoice" ? 20 : 50)) { Fail(path + ".options"); continue; }
                var optionLocals = new HashSet<string>(StringComparer.Ordinal);
                var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var j = 0; j < field.Options.Count; j++)
                {
                    var option = field.Options[j]; var optionPath = path + $".options[{j}]";
                    if (option is null) { Fail(optionPath); continue; }
                    if (option.LocalId is null || !LocalPattern().IsMatch(option.LocalId) || !optionLocals.Add(option.LocalId)) Fail(optionPath + ".localId");
                    if (option.ChoiceId == Guid.Empty) Fail(optionPath + ".choiceId");
                    CheckText(option.Label, draft.Culture, 160, optionPath + ".label", Fail);
                    if (option.Label is not null && option.Label.TryGetValue(draft.Culture, out var label)
                        && label is not null && !labels.Add(label.Normalize().Trim())) Fail(optionPath + ".label." + draft.Culture);
                }
            }
            CheckReceives(draft.Fields, Fail, Refuse);
            if (draft.DocumentReading is { } reading) CheckReading(reading, draft.Fields, Fail);
            if (draft.Sections is not { } sections) return;
            if (sections.Count > 40) { Fail("draft.sections"); return; }
            var previous = 0;
            for (var i = 0; i < sections.Count; i++)
            {
                var section = sections[i]; var path = $"draft.sections[{i}]";
                if (section is null) { Fail(path); continue; }
                // A title starts among the questions, in their order, and never between the block of rows and its questions.
                if (section.Start < previous || section.Start > draft.Fields.Count || (block >= 0 && section.Start > block && section.Start < rowsEnd)) Fail(path + ".start");
                else previous = section.Start;
                CheckText(section.Title, draft.Culture, 80, path + ".title", Fail);
            }
        });
    }
    // DOC1: «Cómo reconocerlo» goes trimmed, up to 1000 characters and visible while the reading is on. Up to five lookups, each
    // filling a different catalog question of choosing one, outside the block, with what another question of the draft read (a text,
    // a number or a date) compared with the option's code or text (only a text) or with a catalog field. A question is named by its
    // FieldId or, when it is new, by its LocalId; whether the field belongs to the catalog is checked when publishing.
    private static void CheckReading(FormDocumentReading reading, IReadOnlyList<FormFieldInput> fields, Action<string> fail)
    {
        const string path = "draft.documentReading";
        if (reading.Recognition?.Trim() is not { } recognition || recognition.Length > FormDocumentReading.MaxRecognitionLength
            || !StorableText.IsStorable(recognition) || !IsStorableText(recognition, allowLineBreaks: true, requireVisible: reading.Enabled))
            fail(path + ".recognition");
        if (reading.Lookups is not { Count: <= FormDocumentReading.MaxLookups } lookups) { fail(path + ".lookups"); return; }
        var filled = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < lookups.Count; i++)
        {
            var lookupPath = $"{path}.lookups[{i}]";
            if (lookups[i] is not { } lookup) { fail(lookupPath); continue; }
            var question = Named(fields, lookup.QuestionId);
            if (question is not { Type: "choice", Source.Catalog: not null } || question.Repeated == true || !filled.Add(question.LocalId))
                fail(lookupPath + ".questionId");
            var source = Named(fields, lookup.SourceQuestionId);
            var byOption = lookup.Field is FormDocumentLookup.Code or FormDocumentLookup.Text;
            if (source is null || source.LocalId == question?.LocalId || source.Repeated == true
                || (byOption ? source.Type is not ("shortText" or "longText") : source.Type is not ("shortText" or "longText" or "decimal" or "date")))
                fail(lookupPath + ".sourceQuestionId");
            if (!byOption && (!Guid.TryParseExact(lookup.Field, "D", out var catalogField) || catalogField == Guid.Empty)) fail(lookupPath + ".field");
        }
    }
    // W3 (UC1-A): what a question receives when the person shares it by a channel is one of three data, on a short or long text outside
    // the block, without a condition (the Flow never prefills one, CO1-A) or a fixed validation (DOC1: what is shared would not pass it);
    // each datum goes to one question, and the location to none while a question asks for it (W1-A). One refusal per question.
    private static void CheckReceives(IReadOnlyList<FormFieldInput> fields, Action<string> fail, Action<string, Error> refuse)
    {
        var asksLocation = fields.Any(field => field?.Type == "location");
        var received = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i]?.Receives is not { } receives) continue;
            var path = $"draft.fields[{i}].receives";
            if (!FormQuestionReceives.IsKnown(receives)) fail(path);
            else if (fields[i].Type is not ("shortText" or "longText") || fields[i].Repeated == true || fields[i].ShowWhen is not null
                || fields[i].Validation is not null)
                refuse(path, FormDraftErrors.ReceivesQuestionInvalid);
            else if (!received.Add(receives)) refuse(path, FormDraftErrors.ReceivesTaken);
            else if (asksLocation && receives == FormQuestionReceives.Location) refuse(path, FormDraftErrors.ReceivesLocationAsked);
        }
    }
    private static FormFieldInput? Named(IReadOnlyList<FormFieldInput> fields, Guid id) => id == Guid.Empty ? null
        : fields.FirstOrDefault(field => field is not null && (field.FieldId == id || field.FieldId is null && Guid.TryParse(field.LocalId, out var local) && local == id));
    // IV2-A: the toggles of a question, each with its key, text and (i), without repeating a key. Whether the standard declares them
    // is checked when saving (FormStandardPolicy).
    private static bool HasValidShape(IReadOnlyList<FormQuestionToggle> toggles) => toggles.Count is >= 1 and <= FormQuestionToggle.MaxToggles
        && toggles.All(toggle => toggle is { Label: not null, Help: not null } && !string.IsNullOrWhiteSpace(toggle.Key))
        && toggles.Select(toggle => toggle.Key).Distinct(StringComparer.Ordinal).Count() == toggles.Count;
    // CA1-A: only an optional decimal is calculated; multiply and percent take two operands and sum up to twenty, each another
    // question named once. Whether they exist and go before is checked when publishing.
    private static bool HasValidShape(FormCalculation calculation, FormFieldInput field)
    {
        if (field.Type != "decimal" || field.Required || calculation.Operands is not { } operands) return false;
        var count = calculation.Operation switch
        {
            FormCalculation.Multiply or FormCalculation.Percent => operands.Count == 2,
            FormCalculation.Sum => operands.Count is >= 1 and <= FormCalculation.MaxSumOperands,
            _ => false,
        };
        Guid? self = field.FieldId ?? (Guid.TryParse(field.LocalId, out var local) ? local : null);
        return count && operands.All(operand => operand != Guid.Empty && operand != self) && operands.Distinct().Count() == operands.Count;
    }
    // CO1-A: a question outside the block names another question and between one and fifty different answers. A location has no
    // condition of its own (UB1-A).
    private static bool HasValidShape(FormShowWhen showWhen, FormFieldInput field)
    {
        if (field.Type is "group" or "location" || field.Repeated == true || showWhen.QuestionId == Guid.Empty
            || showWhen.Values is not { Count: > 0 and <= FormShowWhen.MaxValues } values) return false;
        Guid? self = field.FieldId ?? (Guid.TryParse(field.LocalId, out var local) ? local : null);
        return showWhen.QuestionId != self && values.All(value => value is { Length: > 0 and <= 64 })
            && values.Distinct(StringComparer.Ordinal).Count() == values.Count;
    }
    private static void CheckText(IReadOnlyDictionary<string, string>? texts, string culture, int limit, string path, Action<string> fail, bool utf16 = false)
    {
        if (texts is null || !texts.TryGetValue(culture, out var primary) || string.IsNullOrWhiteSpace(primary)) fail(path + "." + culture);
        if (texts is null) return;
        foreach (var (language, text) in texts)
            if (language is not ("es" or "en") || text is null || (language == culture && string.IsNullOrWhiteSpace(text))
                || (text is not null && ((utf16 ? text.Length : StringInfo.ParseCombiningCharacters(text).Length) > limit
                    || !IsStorableText(text, allowLineBreaks: false, requireVisible: !string.IsNullOrWhiteSpace(text))))) fail(path + "." + language);
    }
    private static bool IsStorableText(string text, bool allowLineBreaks, bool requireVisible)
    {
        var hasVisible = false;
        foreach (var rune in text.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (category == UnicodeCategory.Control)
            {
                if (allowLineBreaks && rune.Value is '\r' or '\n' or '\t') continue;
                return false;
            }
            if (category == UnicodeCategory.Format && rune.Value is not (0x200C or 0x200D)) return false;
            if (category is not (UnicodeCategory.Format or UnicodeCategory.Control or UnicodeCategory.SpaceSeparator
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)) hasVisible = true;
        }
        return !requireVisible || hasVisible;
    }
    [GeneratedRegex("^[A-Z][A-Z0-9]{0,11}\\z", RegexOptions.CultureInvariant)] private static partial Regex PrefixPattern();
    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}\\z", RegexOptions.CultureInvariant)] private static partial Regex LocalPattern();
}
