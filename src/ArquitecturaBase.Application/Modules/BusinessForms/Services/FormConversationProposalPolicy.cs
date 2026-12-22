using System.Globalization;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

/// <summary>
/// AB-338, E4 (rules 3 and 7, ADR 0037): a load conversed with the assistant, with the changes it proposed. A change names its question
/// by FieldId and is translated to the question's key; it is taken in the proposal mode of the one validator, or left out with the code
/// of why, and what was not changed stays. An option is taken by its id or, as the person said it, by the words of its name among what
/// that question offers that person (FormNameWords): the name said whole, or the one option that has every word said; none or
/// several leave it out. In a catalog longer than what is compared, only the name said whole takes an option (the search does not
/// fold accents): some of its words ask. The option a catalog question starts with (IV1-A) fills it on the load's first proposal and
/// is marked while it stays; emptied, it stays empty. Only what the person changed now is told as not taken. Conditions and
/// calculations are the server's, and the reading leaves out what a condition hides. It never saves: the capture checks everything
/// again when the person confirms.
/// </summary>
internal sealed class FormConversationProposalPolicy(IFormEntryReader reader, FormEntryCatalogPolicy catalogs)
{
    /// <summary>A question with up to this many options is asked with them (buttons or a list); with more, by words.</summary>
    public const int AskOptions = 10;

    // The first options of a catalog compared word by word, besides what its search finds: 200, the most a catalog offer takes.
    private const int ComparedPages = 4;

    private static readonly HashSet<string> NoIgnoredWords = [];

    public async Task<StructuredConversationProposal?> ProposeAsync(StructuredConversationProposalRequest request, CancellationToken ct)
    {
        if (await reader.FindDefinitionAsync(request.DefinitionId, request.VersionId, ct) is not { Version: { } version } definition) return null;
        var schema = FormDraftPolicy.Read<FormVersionSchema>(version.SchemaJson);
        var loose = schema.Questions.Where(question => question.Type != "group" && question.Repeated != true).ToArray();
        var context = new Context(request, version.Culture);
        var answers = request.Answers.Where(answer => loose.Any(question => question.Key == answer.Key))
            .ToDictionary(answer => answer.Key, answer => answer.Value, StringComparer.Ordinal);
        var problems = new Dictionary<Guid, string>();
        var asked = request.Changes.Select(change => change.FieldId).ToHashSet();
        foreach (var change in request.Changes)
        {
            var question = loose.FirstOrDefault(candidate => candidate.FieldId == change.FieldId);
            var taken = question is null ? FormRecordErrors.NotAsked : await TakeAsync(question, change.Value, context, ct);
            if (taken.IsFailure) problems[change.FieldId] = taken.Error.Code;
            else if (taken.Value is { } value) answers[question!.Key] = value;
            else answers.Remove(question!.Key);
        }
        var defaults = loose.Where(question => (request.Starting || request.FillDefaultFieldIds?.Contains(question.FieldId) == true)
                && question.Source?.Default is not null && !asked.Contains(question.FieldId) && !answers.ContainsKey(question.Key))
            .ToDictionary(question => question.Key, question => question.Source!.Default!.Value.ToString("D"), StringComparer.Ordinal);
        foreach (var (key, value) in defaults) answers[key] = value;

        // What fails leaves the load, and a question an earlier one hides then is checked again without it.
        IReadOnlyList<StructuredFormCatalogOffer> offers;
        FormRecordAnswerCheck check;
        while (true)
        {
            offers = await OffersAsync(context, schema, answers, ct);
            check = FormRecordAnswerPolicy.Check(schema, answers, offers, FormAnswerCheckMode.Proposal);
            var failed = check.Problems.Select(problem => (Problem: problem, Question: loose.FirstOrDefault(question => question.FieldId == problem.FieldId)))
                .Where(item => item.Question is not null && answers.ContainsKey(item.Question.Key)).ToArray();
            if (failed.Length == 0) break;
            foreach (var (problem, question) in failed)
            {
                answers.Remove(question!.Key);
                // A value the server takes out (an option no longer offered) is no answer of the person: its question is asked again.
                if (!defaults.ContainsKey(question.Key) && asked.Contains(question.FieldId))
                    problems.TryAdd(question.FieldId, Reason(question, problem.Error, check.Answers));
            }
        }

        var lines = new List<StructuredConversationLine>();
        var reading = new Dictionary<Guid, StructuredConversationAnswer>();
        for (var index = 0; index < schema.Questions.Count; index++)
        {
            var question = schema.Questions[index];
            if (question.Type == "group" || question.Repeated == true) continue;
            var answer = check.Answers.FirstOrDefault(value => value.FieldId == question.FieldId);
            var files = request.Files.GetValueOrDefault(question.FieldId) ?? [];
            var display = question.Type is "photo" or "document" ? files.Count == 0 ? null : string.Join(", ", files)
                : answer is null ? null : Display(question, answer, offers, context);
            reading[question.FieldId] = new(answers.GetValueOrDefault(question.Key) ?? Canonical(answer),
                question.Type == "choice" ? display : null, files.Count == 0 ? null : files);
            if (question.ShowWhen is { } showWhen && !FormRecordAnswerPolicy.Shown(showWhen, check.Answers)) continue;
            var options = answer is null && question.Type == "choice" ? await OptionsAsync(question, context, ct) : null;
            var untouchedDefault = question.Source?.Default is { } start && answers.GetValueOrDefault(question.Key) == start.ToString("D")
                && !asked.Contains(question.FieldId)
                && (defaults.ContainsKey(question.Key)
                    || (request.DefaultFieldIds is null ? !request.Starting : request.DefaultFieldIds.Contains(question.FieldId)));
            lines.Add(new(question.FieldId, question.Key, question.Type, context.Text(question.Label), Section(schema, index, context),
                question.Required && question.Calculation is null, display, untouchedDefault,
                question.Calculation is not null, options));
        }
        var name = FormDraftPolicy.Read<Dictionary<string, string>>(version.NameJson);
        IReadOnlyList<CanonicalFormField> visible = [.. schema.Questions.Where(question =>
            question.ShowWhen is not { } showWhen || FormRecordAnswerPolicy.Shown(showWhen, check.Answers))];
        return new(FormConversationReadingPolicy.Build(name, visible, version.Culture, request.Culture, reading), answers, lines,
            problems.Select(problem => new StructuredConversationProblem(problem.Key, problem.Value)).ToArray()) { FormIcon = definition.Icon };
    }

    private sealed record Context(StructuredConversationProposalRequest Request, string OriginalCulture)
    {
        public string Culture => Request.Culture;
        public string Text(IReadOnlyDictionary<string, string> texts) =>
            texts.TryGetValue(Culture, out var text) && !string.IsNullOrWhiteSpace(text) ? text : texts[OriginalCulture];
    }

    // A change as the capture takes it: null empties an optional question.
    private async Task<Result<string?>> TakeAsync(CanonicalFormField question, string? value, Context context, CancellationToken ct)
    {
        if (question.Calculation is not null || question.Type is not ("shortText" or "longText" or "decimal" or "date" or "boolean" or "choice"))
            return FormRecordErrors.NotAsked;
        if (string.IsNullOrWhiteSpace(value)) return question.Required ? FormRecordErrors.AnswerRequired : Result.Success<string?>(null);
        var trimmed = value.Trim();
        if (question.Type == "choice")
        {
            var choice = await ChooseAsync(question, trimmed, context, ct);
            return choice.IsSuccess ? choice.Value : choice.Error;
        }
        if (FormAnswerTypeIndex.Find(question.Type)?.Answer(question, trimmed, []) is { IsSuccess: true }) return trimmed;
        // A text is refused for its length or for characters that cannot be saved.
        return question.Type is "shortText" or "longText" && (question.MaxLength is null || trimmed.Length <= question.MaxLength)
            ? FormRecordErrors.NotStorable : Reason(question.Type);
    }

    private async Task<Result<string>> ChooseAsync(CanonicalFormField question, string value, Context context, CancellationToken ct)
    {
        if (Guid.TryParseExact(value, "D", out var id)) return id.ToString("D");
        var words = FormNameWords.Of(value, NoIgnoredWords);
        if (words.Count == 0) return FormRecordErrors.NotAnOption;
        var (candidates, whole) = question.Source?.Catalog is null
            ? ((question.Options ?? []).Select(option => (Id: option.ChoiceId, Title: context.Text(option.Label))).ToArray(), true)
            : await CatalogCandidatesAsync(question, value, context, ct);
        // The name said whole, or else the one option whose name has every word said.
        var exact = candidates.Where(candidate => FormNameWords.Of(candidate.Title, NoIgnoredWords).SetEquals(words)).ToArray();
        var chosen = exact.Length > 0 ? exact
            : candidates.Where(candidate => words.IsSubsetOf(FormNameWords.Of(candidate.Title, NoIgnoredWords))).ToArray();
        if (!whole)
        {
            // Not every option was compared and the search does not fold accents: only the name as it is written is sure.
            var written = candidates.Where(candidate => string.Equals(candidate.Title.Trim(), value, StringComparison.OrdinalIgnoreCase)).ToArray();
            return written.Length switch
            {
                1 => written[0].Id.ToString("D"),
                > 1 => FormRecordErrors.AmbiguousOption,
                _ => FormRecordErrors.ExactOptionRequired,
            };
        }
        return chosen.Length switch { 1 => chosen[0].Id.ToString("D"), 0 => FormRecordErrors.NotAnOption, _ => FormRecordErrors.AmbiguousOption };
    }

    // What the question offers the person that the words could name: what its search finds and its first options, compared here
    // because the search does not fold accents, and whether those were all its options. At most five reads of the catalog.
    private async Task<((Guid Id, string Title)[] Candidates, bool Whole)> CatalogCandidatesAsync(CanonicalFormField question, string value,
        Context context, CancellationToken ct)
    {
        var whole = false;
        var found = new Dictionary<Guid, string>();
        var searched = await catalogs.ListAsync(context.Request.ActorUserId, question, context.Culture,
            new ListFormEntryOptionsRequest { Search = value, Page = 1, PageSize = ListFormEntryOptionsRequest.MaximumPageSize }, ct);
        if (searched.IsSuccess) foreach (var item in searched.Value.Items) found.TryAdd(item.Id, item.Title);
        for (var page = 1; page <= ComparedPages; page++)
        {
            var listed = await catalogs.ListAsync(context.Request.ActorUserId, question, context.Culture,
                new ListFormEntryOptionsRequest { Page = page, PageSize = ListFormEntryOptionsRequest.MaximumPageSize }, ct);
            if (listed.IsFailure) break;
            foreach (var item in listed.Value.Items) found.TryAdd(item.Id, item.Title);
            if (listed.Value.Items.Count < ListFormEntryOptionsRequest.MaximumPageSize)
            {
                whole = true;
                break;
            }
        }
        return (found.Select(item => (item.Key, item.Value)).ToArray(), whole);
    }

    // Up to ten options to ask a question with, as that person is offered them; null with more.
    private async Task<IReadOnlyList<StructuredConversationOption>?> OptionsAsync(CanonicalFormField question, Context context, CancellationToken ct)
    {
        if (question.Source?.Catalog is null)
            return question.Options is { Count: > 0 and <= AskOptions } own
                ? own.Select(option => new StructuredConversationOption(option.ChoiceId, context.Text(option.Label))).ToArray() : null;
        var listed = await catalogs.ListAsync(context.Request.ActorUserId, question, context.Culture,
            new ListFormEntryOptionsRequest { Page = 1, PageSize = AskOptions + 1 }, ct);
        return listed.IsSuccess && listed.Value.TotalCount is > 0 and <= AskOptions
            ? listed.Value.Items.Select(item => new StructuredConversationOption(item.Id, item.Title)).ToArray() : null;
    }

    // What the check needs of each catalog question answered, question by question: an option that person is no longer offered
    // leaves only that answer.
    private async Task<IReadOnlyList<StructuredFormCatalogOffer>> OffersAsync(Context context, FormVersionSchema schema,
        IReadOnlyDictionary<string, string> answers, CancellationToken ct)
    {
        var offers = new List<StructuredFormCatalogOffer>();
        foreach (var (fieldId, ids) in FormConversationCapturePolicy.Chosen(schema, answers).Chosen)
        {
            var offered = await catalogs.OffersAsync(context.Request.ActorUserId, schema,
                new Dictionary<Guid, IReadOnlyList<Guid>> { [fieldId] = ids }, context.Culture, context.OriginalCulture, ct);
            if (offered.IsSuccess) offers.AddRange(offered.Value);
        }
        return offers;
    }

    // What the person reads of an answer: the text a rule's message writes (dates only with numbers, numbers by the language's region).
    private static string Display(CanonicalFormField question, FormRecordAnswer answer, IReadOnlyList<StructuredFormCatalogOffer> offers,
        Context context)
    {
        object? value = answer.Type switch
        {
            "shortText" or "longText" => answer.Text,
            "decimal" => answer.Decimal?.ToString(CultureInfo.InvariantCulture),
            "date" => answer.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "boolean" => answer.Boolean,
            "choice" when answer.ChoiceId is { } id => new StructuredRecordChoiceValue(id.ToString("D"), ChoiceTitle(question, id, offers, context)),
            _ => null,
        };
        return FormActionMessagePolicy.Value(new(question.FieldId, question.Key, answer.Type, "", value), context.Culture);
    }

    private static string ChoiceTitle(CanonicalFormField question, Guid id, IReadOnlyList<StructuredFormCatalogOffer> offers, Context context)
    {
        if (question.Source?.Catalog is null)
            return question.Options?.FirstOrDefault(option => option.ChoiceId == id) is { } own ? context.Text(own.Label) : "";
        var option = offers.FirstOrDefault(offer => offer.FieldId == question.FieldId)?.Options.FirstOrDefault(item => item.Id == id);
        return option?.Translations is { } texts && texts.TryGetValue(context.Culture, out var text) ? text.Text : option?.Text ?? "";
    }

    // The answer as the capture keeps it, for the reading: a calculation by its number.
    private static string? Canonical(FormRecordAnswer? answer) => answer?.Decimal?.ToString(CultureInfo.InvariantCulture);

    // The section a question is in: the last title that starts at or before it.
    private static string? Section(FormVersionSchema schema, int index, Context context) =>
        schema.Sections?.Where(section => section.Start <= index).OrderBy(section => section.Start).LastOrDefault() is { } section
            ? context.Text(section.Title) : null;

    private static string Reason(CanonicalFormField question, Error error, IReadOnlyList<FormRecordAnswer> known) =>
        error != FormRecordErrors.InvalidResponse ? error.Code
        : question.Calculation is not null || question.ShowWhen is { } showWhen && !FormRecordAnswerPolicy.Shown(showWhen, known)
            ? FormRecordErrors.NotAsked.Code
            : Reason(question.Type).Code;

    private static Error Reason(string type) => type switch
    {
        "choice" => FormRecordErrors.NotAnOption,
        "date" => FormRecordErrors.NotADate,
        "decimal" => FormRecordErrors.NotANumber,
        "boolean" => FormRecordErrors.NotYesOrNo,
        "shortText" or "longText" => FormRecordErrors.TooLong,
        _ => FormRecordErrors.NotAsked,
    };
}
