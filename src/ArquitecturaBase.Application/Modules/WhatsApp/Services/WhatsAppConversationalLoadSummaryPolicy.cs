using System.Globalization;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed record WhatsAppConversationalLoadAnswer(IReadOnlyList<WhatsAppConversationalLoadMessage> Messages,
    int SummaryButtons, bool CarriesValues, Guid? AnswerFieldId, IReadOnlyCollection<Guid> ReviewFieldIds, IReadOnlyCollection<Guid> DefaultFieldIds);

internal static class WhatsAppConversationalLoadSummaryPolicy
{
    // The questions of files of a form (FormPhotoAnswerType and FormDocumentFileAnswerType).
    private static readonly HashSet<string> FileTypes = new(["photo", "document"], StringComparer.Ordinal);

    public static WhatsAppConversationalLoadAnswer Build(WhatsAppConversationalLoad load, WhatsAppConversationalLoadTurnPlan plan,
        StructuredConversationProposal made, IReadOnlyDictionary<string, string> before, bool changed, WhatsAppConversationalLoadFileStep? step,
        IReadOnlyList<WhatsAppConversationalLoadFile> files, IReadOnlyList<WhatsAppConversationalLoadGoneFile> gone, string? opening)
    {
        var culture = load.Culture;
        var missing = Missing(made, files);
        // «Confirmar» only when nothing required is missing, files included: what is missing is asked first.
        var summary = step?.Question is null && (missing.Count == 0 || load.ReceiptUncertain);
        var lead = Lead(load, plan, made, summary, step, gone, opening);
        var reviewIds = load.ReceiptUncertain ? load.ReviewFieldIds : NextReviewFieldIds(load, made, before, plan, changed);
        var defaultIds = NextDefaultFieldIds(made);
        var answerFieldId = step?.Question is not null ? Guid.Empty : !summary && missing.Count > 0 ? missing[0].FieldId : (Guid?)null;
        var messages = step?.Question is { } question
            ? lead is null ? question : [new(lead), .. question]
            : summary
            ? WhatsAppConversationalLoadTextPolicy.Summary(made.FormTitle, lead, Lines(made, before, plan, changed, load.Files, files, reviewIds, culture), culture)
            : WhatsAppConversationalLoadTextPolicy.Missing(lead, [.. missing.Select(line => line.Label)], Ask(missing[0], made), culture);
        var carriesValues = summary || lead is not null || step?.Pending?.Kind == WhatsAppConversationalLoadPendingKind.Use;
        return new(messages, summary ? messages.Count - 1 : -1, carriesValues, answerFieldId, reviewIds, defaultIds);
    }

    private static string? Lead(WhatsAppConversationalLoad load, WhatsAppConversationalLoadTurnPlan plan, StructuredConversationProposal made,
        bool summary, WhatsAppConversationalLoadFileStep? step, IReadOnlyList<WhatsAppConversationalLoadGoneFile> gone, string? opening)
    {
        var culture = load.Culture;
        var form = made.FormTitle;
        var lead = plan.Payload.Intent switch
        {
            WhatsAppConversationalLoadIntents.Unsure => Text(summary ? "LoadAskCancel" : "LoadAskCancelMissing", culture, form),
            WhatsAppConversationalLoadIntents.OtherForm => Text(summary ? "LoadOtherForm" : "LoadOtherFormMissing", culture, form),
            // The summary as it was sealed: «Confirmar» repeats that receipt and the owner answers what it saved.
            _ when load.ReceiptUncertain => Text("LoadReceiptUncertain", culture),
            _ => NotTaken(made, culture),
        };
        if (step?.Lead is { } filed) lead = lead is null ? filed : filed + "\n\n" + lead;
        if (!load.ReceiptUncertain && gone.Count > 0)
        {
            var goneLead = WhatsAppConversationalLoadReplyPolicy.FilesGone(gone, culture, plan.TimeZoneId);
            lead = lead is null ? goneLead : goneLead + "\n\n" + lead;
        }
        if (opening is not null) lead = lead is null ? opening : opening + "\n\n" + lead;
        return lead;
    }

    // What the person still has to answer: the visible required questions without a value, not computed, and a question of files without
    // one of the load's.
    // E5: a question of files with fewer than its minimum is missing too, whether required or not, once it has any.
    public static List<StructuredConversationLine> Missing(StructuredConversationProposal made, IReadOnlyList<WhatsAppConversationalLoadFile> files)
    {
        var minimum = WhatsAppConversationalLoadFileStepPolicy.Questions(made).ToDictionary(question => question.FieldId, question => question.MinFiles);
        return [.. made.Lines.Where(line => FileTypes.Contains(line.Type)
            ? files.Count(file => file.FieldId == line.FieldId) < Math.Max(line.Required ? 1 : 0, minimum.GetValueOrDefault(line.FieldId, 0))
            : line.Required && !line.IsComputed && line.Display is null)];
    }

    public static WhatsAppConversationalLoadAsk Ask(StructuredConversationLine line, StructuredConversationProposal? made = null) => line.Type switch
    {
        _ when FileTypes.Contains(line.Type) => new(line.Label, WhatsAppConversationalLoadAskKind.File, MinFiles: made is null ? 0
            : WhatsAppConversationalLoadFileStepPolicy.Questions(made).FirstOrDefault(question => question.FieldId == line.FieldId)?.MinFiles ?? 0),
        "boolean" => new(line.Label, WhatsAppConversationalLoadAskKind.YesNo),
        "choice" => new(line.Label, WhatsAppConversationalLoadAskKind.Options, line.Options?.Select(option => option.Title).ToArray()),
        _ => new(line.Label, WhatsAppConversationalLoadAskKind.Text),
    };

    private static List<WhatsAppConversationalLoadLine> Lines(StructuredConversationProposal made, IReadOnlyDictionary<string, string> before,
        WhatsAppConversationalLoadTurnPlan plan, bool changed, IReadOnlyList<WhatsAppConversationalLoadFile> filesBefore,
        IReadOnlyList<WhatsAppConversationalLoadFile> files, IReadOnlyCollection<Guid> reviewFieldIds, string culture)
    {
        var reviewSet = reviewFieldIds.ToHashSet();
        return [.. made.Lines.Select(line =>
        {
            if (FileTypes.Contains(line.Type))
            {
                var (display, count, moved) = WhatsAppConversationalLoadFileStepPolicy.Line(line.FieldId, filesBefore, files, plan.Described, culture, plan.TimeZoneId);
                return new WhatsAppConversationalLoadLine(line.Label, display, line.Section,
                    Changed: moved && filesBefore.Any(file => file.FieldId == line.FieldId), Files: count);
            }
            var taken = Taken(line, made, before, changed);
            var review = reviewSet.Contains(line.FieldId);
            // The words go only as the person wrote them in the turn that took the value.
            return new WhatsAppConversationalLoadLine(line.Label, line.Display, line.Section, line.IsDefault,
                taken && before.ContainsKey(line.Key), review,
                review && taken && plan.Said.Contains(line.FieldId) ? plan.Heard[line.FieldId] : null);
        })];
    }

    private static bool Taken(StructuredConversationLine line, StructuredConversationProposal made, IReadOnlyDictionary<string, string> before,
        bool changed) => changed && made.Answers.GetValueOrDefault(line.Key) != before.GetValueOrDefault(line.Key);

    private static Guid[] NextDefaultFieldIds(StructuredConversationProposal made) =>
        [.. made.Lines.Where(line => line.IsDefault).Select(line => line.FieldId)];

    // Deduced (CC-D4): a value taken that is not an untouched initial default and is not, by whole words or numbers, in what the person
    // wrote; persists across revisions until the person writes it literally or changes it.
    private static Guid[] NextReviewFieldIds(WhatsAppConversationalLoad load, StructuredConversationProposal made,
        IReadOnlyDictionary<string, string> before, WhatsAppConversationalLoadTurnPlan plan, bool changed)
    {
        var previous = load.ReviewFieldIds.ToHashSet();
        var result = new List<Guid>();
        foreach (var line in made.Lines)
        {
            if (line.Display is null || line.IsDefault || line.IsComputed || FileTypes.Contains(line.Type)) continue;
            if (Taken(line, made, before, changed))
            {
                if (!WhatsAppConversationalLoadMentionPolicy.ContainsValue(plan.Written, line.Display)) result.Add(line.FieldId);
            }
            else if (previous.Contains(line.FieldId) && !WhatsAppConversationalLoadMentionPolicy.ContainsValue(plan.Written, line.Display))
            {
                result.Add(line.FieldId);
            }
        }
        return [.. result];
    }

    // What was not taken, one line per question, with the owner's reason in the person's language.
    private static string? NotTaken(StructuredConversationProposal made, string culture)
    {
        var lines = made.Problems.Select(problem => made.Lines.FirstOrDefault(line => line.FieldId == problem.FieldId) is { } line
                && ErrorMessages.ResourceManager.GetString(problem.Code, CultureInfo.GetCultureInfo(culture)) is { Length: > 0 } reason
            ? Text("LoadNotTaken", culture, line.Label, reason) : null).OfType<string>().Distinct().ToArray();
        return lines.Length == 0 ? null : string.Join('\n', lines);
    }

    private static string Text(string key, string culture, params object[] values) => WhatsAppConversationalLoadReplyPolicy.Text(key, culture, values);
}
