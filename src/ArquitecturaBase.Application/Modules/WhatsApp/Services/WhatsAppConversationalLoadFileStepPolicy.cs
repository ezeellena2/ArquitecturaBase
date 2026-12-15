using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// AB-338, E5 (rules 2 and 3, tables CC2, CC3 and CC5): what a file of the chat does to a load, and what a tap on a question about a file
/// does. A file is attached without reading it, to the question that takes it; with more than one it asks which, a full question asks
/// to replace or which to take out, and one that no question takes, or a load full of files, is said with its reason and stays in the
/// chat. A file is named by its time or its name; taking one out by words asks which when they fit more than one. Every question is the
/// revision's (<see cref="WhatsAppConversationalLoadPending"/>), and a tap is read against it. Pure: the turn applies the step under the
/// lock, in another revision.
/// </summary>
internal static class WhatsAppConversationalLoadFileStepPolicy
{
    /// <summary>The visible questions of files of what the owner made of the load, with what each takes.</summary>
    public static IReadOnlyList<WhatsAppConversationalLoadFileQuestion> Questions(StructuredConversationProposal made) =>
        [.. made.Lines.Where(line => line.Type is WhatsAppConversationalLoadFilePolicy.PhotoType or WhatsAppConversationalLoadFilePolicy.DocumentType)
            .Select(line =>
            {
                var read = made.Reading.Questions.FirstOrDefault(question => question.FieldId == line.FieldId);
                return new WhatsAppConversationalLoadFileQuestion(line.FieldId, line.Type, line.Label, Math.Max(read?.MinFiles ?? 0, line.Required ? 1 : 0),
                    Math.Clamp(read?.MaxFiles ?? WhatsAppConversationalLoad.MaxFiles, 1, WhatsAppConversationalLoad.MaxFiles));
            })];

    /// <summary>A file that arrived: where it goes, or what is asked about it, or why it stays in the chat.</summary>
    public static WhatsAppConversationalLoadFileStep Arrive(WhatsAppConversationalLoadGoneFile arrived, string form,
        IReadOnlyList<WhatsAppConversationalLoadFileQuestion> questions, IReadOnlyList<WhatsAppConversationalLoadFile> files,
        IReadOnlyDictionary<Guid, WhatsAppConversationalLoadGoneFile> described, string culture, string timeZoneId, Guid? fieldId = null)
    {
        var placement = WhatsAppConversationalLoadFilePolicy.Place(arrived.IsPhoto, arrived.MessageId, questions, files, fieldId);
        var question = placement.FieldIds.Count == 1 ? questions.First(candidate => candidate.FieldId == placement.FieldIds[0]) : null;
        switch (placement.Kind)
        {
            case WhatsAppConversationalLoadPlacementKind.Attach:
                var attached = WhatsAppConversationalLoadFilePolicy.Attach(files, question!.FieldId, question.Type, arrived.MessageId);
                return new(attached, null, WhatsAppConversationalLoadTextPolicy.Attached(question, arrived.IsPhoto,
                    attached.Count(file => file.FieldId == question.FieldId), culture), null);
            case WhatsAppConversationalLoadPlacementKind.Ask:
                var labels = placement.FieldIds.Select(id => questions.First(candidate => candidate.FieldId == id).Label).ToArray();
                return Asked(files, new(WhatsAppConversationalLoadPendingKind.Question, arrived.MessageId, placement.FieldIds),
                    WhatsAppConversationalLoadTextPolicy.AskQuestion(null, arrived.IsPhoto, arrived.Name, labels, culture));
            case WhatsAppConversationalLoadPlacementKind.Replace:
                var held = described[placement.Replaced!.Value];
                return Asked(files, new(WhatsAppConversationalLoadPendingKind.Replace, arrived.MessageId, [question!.FieldId]),
                    WhatsAppConversationalLoadTextPolicy.AskReplace(null, question.Label, WhatsAppConversationalLoadTextPolicy.Name(held, culture, timeZoneId),
                        WhatsAppConversationalLoadTextPolicy.Name(arrived, culture, timeZoneId), culture));
            case WhatsAppConversationalLoadPlacementKind.Room:
                var titles = Held(files, question!.FieldId).Select(file => WhatsAppConversationalLoadTextPolicy.Title(described[file.MessageId], culture, timeZoneId))
                    .ToArray();
                return Asked(files, new(WhatsAppConversationalLoadPendingKind.Room, arrived.MessageId, [question.FieldId]),
                    WhatsAppConversationalLoadTextPolicy.AskRoom(null, question.Label, titles, culture));
            case WhatsAppConversationalLoadPlacementKind.NoQuestion:
                return new(files, null, WhatsAppConversationalLoadTextPolicy.NotTaken(form, arrived.IsPhoto, culture), null);
            case WhatsAppConversationalLoadPlacementKind.LoadFull:
                return new(files, null, WhatsAppConversationalLoadTextPolicy.LoadFull(culture), null);
            default:
                return new(files, null, null, null);
        }
    }

    /// <summary>
    /// «sacá la foto»: the file named by its time or its name, among the load's files. One that fits goes and more than one asks which
    /// (up to ten); with nothing named, a load with a single file takes it out, and words that fit none ask among all.
    /// </summary>
    public static WhatsAppConversationalLoadFileStep Remove(string? named, string form, IReadOnlyList<WhatsAppConversationalLoadFileQuestion> questions,
        IReadOnlyList<WhatsAppConversationalLoadFile> files, IReadOnlyDictionary<Guid, WhatsAppConversationalLoadGoneFile> described, string culture,
        string timeZoneId)
    {
        if (files.Count == 0) return new(files, null, null, null);
        var fitting = files.Where(file => Fits(described[file.MessageId], named, timeZoneId)).ToArray();
        var candidates = fitting.Length == 0 ? [.. files] : fitting;
        if (fitting.Length == 1) return Removed(files, fitting[0].MessageId, described, culture, timeZoneId);
        var shown = candidates.Take(WhatsAppConversationalLoad.MaxFiles).ToArray();
        var field = shown.Select(file => file.FieldId).Distinct().Count() == 1 ? questions.FirstOrDefault(question => question.FieldId == shown[0].FieldId) : null;
        return Asked(files, new(WhatsAppConversationalLoadPendingKind.Remove, null, [.. shown.Select(file => file.MessageId)]),
            WhatsAppConversationalLoadTextPolicy.AskRemove(null, field?.Label ?? form, shown.All(file => described[file.MessageId].IsPhoto),
                [.. shown.Select(file => WhatsAppConversationalLoadTextPolicy.Title(described[file.MessageId], culture, timeZoneId))], culture));
    }

    /// <summary>
    /// What the revision asked about a file, read again: <see cref="Options"/> are the titles its tap is compared with, in the order of
    /// their places.
    /// </summary>
    public static IReadOnlyList<string> Options(WhatsAppConversationalLoadPending pending, IReadOnlyList<WhatsAppConversationalLoadFileQuestion> questions,
        IReadOnlyList<WhatsAppConversationalLoadFile> files, IReadOnlyDictionary<Guid, WhatsAppConversationalLoadGoneFile> described, string culture,
        string timeZoneId) => WhatsAppConversationalLoadTextPolicy.Titles(pending.Kind switch
        {
            WhatsAppConversationalLoadPendingKind.Question => [.. pending.Choices.Select(id => questions.FirstOrDefault(question => question.FieldId == id)?.Label ?? "")],
            WhatsAppConversationalLoadPendingKind.Remove => [.. pending.Choices.Select(id => described.TryGetValue(id, out var file)
                ? WhatsAppConversationalLoadTextPolicy.Title(file, culture, timeZoneId) : "")],
            WhatsAppConversationalLoadPendingKind.Replace => WhatsAppConversationalLoadTextPolicy.ReplaceOptions(culture),
            WhatsAppConversationalLoadPendingKind.Use => WhatsAppConversationalLoadTextPolicy.UseOptions(pending.Values?.Count ?? 0, culture),
            _ => [.. Held(files, pending.Choices[0]).Select(file => WhatsAppConversationalLoadTextPolicy.Title(DescribedOrDefault(file, described), culture, timeZoneId)),
                WhatsAppConversationalLoadTextPolicy.NotAdd(culture)],
        });

    /// <summary>
    /// The tap on the option of a place of what the revision asked: the step it makes, or null when that place no longer reads as the
    /// title tapped (an old button). Using what a file says is the caller's: it proposes <see cref="WhatsAppConversationalLoadPending.Values"/>.
    /// </summary>
    public static WhatsAppConversationalLoadFileStep? Answer(WhatsAppConversationalLoadPending pending, int place, string? title, string form,
        IReadOnlyList<WhatsAppConversationalLoadFileQuestion> questions, IReadOnlyList<WhatsAppConversationalLoadFile> files,
        IReadOnlyDictionary<Guid, WhatsAppConversationalLoadGoneFile> described, string culture, string timeZoneId)
    {
        var options = Options(pending, questions, files, described, culture, timeZoneId);
        if (place < 0 || place >= options.Count || options[place] != title) return null;
        var arrived = pending.MessageId is { } messageId && described.TryGetValue(messageId, out var file) ? file : null;
        switch (pending.Kind)
        {
            case WhatsAppConversationalLoadPendingKind.Question when arrived is not null:
                return Arrive(arrived, form, questions, files, described, culture, timeZoneId, pending.Choices[place]);
            case WhatsAppConversationalLoadPendingKind.Remove:
                return files.Any(held => held.MessageId == pending.Choices[place]) ? Removed(files, pending.Choices[place], described, culture, timeZoneId) : null;
            case WhatsAppConversationalLoadPendingKind.Replace when arrived is not null:
                var replaced = Held(files, pending.Choices[0]).FirstOrDefault();
                if (place == 1 || replaced is null) return new(files, null, Text("LoadFileKept", culture), null);
                return new(WhatsAppConversationalLoadFilePolicy.Replace(files, replaced.MessageId, arrived.MessageId), null, Text("LoadFileReplaced", culture), null);
            case WhatsAppConversationalLoadPendingKind.Use:
                return new(files, null, place == 0 ? null : Text("LoadNotUsed", culture), null) { Use = place == 0 ? pending.Values : null };
            case WhatsAppConversationalLoadPendingKind.Room when arrived is not null:
                var held = Held(files, pending.Choices[0]);
                if (place >= held.Count) return new(files, null, Text("LoadFileNotAdded", culture), null);
                var room = Removed(files, held[place].MessageId, described, culture, timeZoneId);
                var question = questions.FirstOrDefault(candidate => candidate.FieldId == pending.Choices[0]);
                if (question is null) return room;
                var attached = WhatsAppConversationalLoadFilePolicy.Attach(room.Files, question.FieldId, question.Type, arrived.MessageId);
                return new(attached, null, room.Lead + " " + WhatsAppConversationalLoadTextPolicy.Attached(question, arrived.IsPhoto,
                    attached.Count(kept => kept.FieldId == question.FieldId), culture), null);
            default:
                return null;
        }
    }

    /// <summary>
    /// A question of files in the summary: its files counted and named, how many it holds, and whether they changed since the summary
    /// before (another file, one less or one more).
    /// </summary>
    public static (string? Display, int Count, bool Changed) Line(Guid fieldId, IReadOnlyList<WhatsAppConversationalLoadFile> before,
        IReadOnlyList<WhatsAppConversationalLoadFile> after, IReadOnlyDictionary<Guid, WhatsAppConversationalLoadGoneFile> described, string culture,
        string timeZoneId)
    {
        var now = Held(after, fieldId);
        var was = Held(before, fieldId);
        return (WhatsAppConversationalLoadTextPolicy.Files([.. now.Select(file => DescribedOrDefault(file, described))], culture, timeZoneId), now.Count,
            !now.Select(file => file.MessageId).SequenceEqual(was.Select(file => file.MessageId)));
    }

    private static WhatsAppConversationalLoadFileStep Asked(IReadOnlyList<WhatsAppConversationalLoadFile> files, WhatsAppConversationalLoadPending pending,
        IReadOnlyList<WhatsAppConversationalLoadMessage> question) => new(files, pending, null, question);

    private static WhatsAppConversationalLoadFileStep Removed(IReadOnlyList<WhatsAppConversationalLoadFile> files, Guid messageId,
        IReadOnlyDictionary<Guid, WhatsAppConversationalLoadGoneFile> described, string culture, string timeZoneId)
    {
        var file = described[messageId];
        var said = file.IsPhoto
            ? Text("LoadPhotoRemoved", culture, WhatsAppConversationalLoadTextPolicy.Time(file, timeZoneId))
            : Text("LoadFileRemoved", culture, WhatsAppConversationalLoadTextPolicy.Escape(file.Name));
        return new(WhatsAppConversationalLoadFilePolicy.Remove(files, messageId), null, said, null);
    }

    private static List<WhatsAppConversationalLoadFile> Held(IReadOnlyList<WhatsAppConversationalLoadFile> files, Guid fieldId) =>
        [.. files.Where(file => file.FieldId == fieldId).OrderBy(file => file.Position)];

    private static WhatsAppConversationalLoadGoneFile DescribedOrDefault(WhatsAppConversationalLoadFile file,
        IReadOnlyDictionary<Guid, WhatsAppConversationalLoadGoneFile> described) =>
        described.TryGetValue(file.MessageId, out var found)
            ? found
            : new(file.MessageId, file.Type == WhatsAppConversationalLoadFilePolicy.PhotoType, "", DateTime.UnixEpoch);

    // A file fits the words that name it: its time as the chat shows it («10:22», or «9:05» without the leading zero) or its name, or any
    // file when nothing was named.
    private static bool Fits(WhatsAppConversationalLoadGoneFile file, string? named, string timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(named)) return true;
        var time = WhatsAppConversationalLoadTextPolicy.Time(file, timeZoneId);
        if (ContainsTime(named, time) || time[0] == '0' && ContainsTime(named, time[1..])) return true;
        return !file.IsPhoto && (named.Contains(file.Name, StringComparison.OrdinalIgnoreCase)
            || file.Name.Contains(named.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static bool ContainsTime(string text, string time)
    {
        var start = 0;
        while ((start = text.IndexOf(time, start, StringComparison.Ordinal)) >= 0)
        {
            var end = start + time.Length;
            if ((start == 0 || !char.IsDigit(text[start - 1])) && (end == text.Length || !char.IsDigit(text[end]))) return true;
            start++;
        }
        return false;
    }

    private static string Text(string key, string culture, params object[] values) => WhatsAppConversationalLoadReplyPolicy.Text(key, culture, values);
}
