using System.Globalization;
using System.Text;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// AB-338, E4 (rule 3, CC-D4 and CC-D5): the fixed texts of a load, in the conversation's language, with the names of the form and of
/// each question in bold. What is missing is asked one question at a time: buttons up to three options, a list up to ten (a title of 24)
/// and words past that. The summary shows every visible question; when it does not fit with its buttons (1.024 characters) it goes whole
/// in texts of up to 4.096, split between questions, and the buttons go in a last short message. An answer that does not fit alone goes
/// on in the next message with «(sigue)», split between words and never inside a composed character. Nothing is cut. A value shown escapes
/// the marks of the format and indents its lines, so none can imitate «*Pregunta:* valor». Pure.
/// </summary>
internal static class WhatsAppConversationalLoadTextPolicy
{
    public const int ButtonBodyMax = 1024;
    public const int TextMax = 4096;
    public const int ButtonTitleMax = 20;
    public const int RowTitleMax = 24;
    public const int MaxButtons = 3;
    public const int MaxRows = 10;

    // The widest header of a part, so a part never passes TextMax whatever its number.
    private const int PartNumberWidth = 999;

    // A zero-width non-joiner on each side of a mark leaves it without the word boundary WhatsApp needs to format, while staying visible.
    private const char Unmarked = '\u200C';
    private const string Indent = "    ";

    /// <summary>The summary: one message with its three buttons, or the texts of a long one and a last message with the buttons.</summary>
    public static IReadOnlyList<WhatsAppConversationalLoadMessage> Summary(string form, string? lead,
        IReadOnlyList<WhatsAppConversationalLoadLine> lines, string culture)
    {
        var buttons = SummaryButtons(culture);
        var blocks = Blocks(lines, culture);
        var single = new StringBuilder();
        if (lead is not null) single.Append(lead).Append("\n\n");
        single.Append(Text("LoadSummaryTitle", culture, form)).Append("\n\n");
        for (var index = 0; index < blocks.Count; index++)
            single.Append(index == 0 ? "" : "\n").Append(blocks[index].Render(index == 0));
        if (single.Length <= ButtonBodyMax) return [new(single.ToString(), buttons)];

        var header = Text("LoadSummaryPart", culture, form, PartNumberWidth, PartNumberWidth).Length + 2;
        // A lead that would leave the first part little room goes before it, in texts of its own.
        var messages = new List<WhatsAppConversationalLoadMessage>();
        if (lead is not null && lead.Length + 2 > (TextMax - header) / 2)
        {
            messages.AddRange(Pieces(lead).Select(piece => new WhatsAppConversationalLoadMessage(piece)));
            lead = null;
        }
        var parts = Split(blocks, header, lead is null ? 0 : lead.Length + 2);
        for (var index = 0; index < parts.Count; index++)
            messages.Add(new((index == 0 && lead is not null ? lead + "\n\n" : "")
                + Text("LoadSummaryPart", culture, form, index + 1, parts.Count) + "\n\n" + parts[index]));
        messages.Add(new(SummaryQuestion(form, lines, culture), buttons));
        return messages;
    }

    // «¿Guardo *…* con estos N datos y M adjuntos?» (CC2): the questions answered, and the files apart (E5).
    private static string SummaryQuestion(string form, IReadOnlyList<WhatsAppConversationalLoadLine> lines, string culture)
    {
        var filled = lines.Count(line => line.Display is not null && line.Files is null);
        var attached = lines.Sum(line => line.Files ?? 0);
        if (attached == 0)
            return filled == 1 ? Text("LoadSummaryQuestionOne", culture, form) : Text("LoadSummaryQuestion", culture, form, filled);
        var files = attached == 1 ? Text("LoadFileOne", culture) : Text("LoadFilesMany", culture, attached);
        return filled == 0 ? Text("LoadSummaryQuestionOnlyFiles", culture, form, files)
            : Text("LoadSummaryQuestionFiles", culture, form, filled == 1 ? Text("LoadDataOne", culture) : Text("LoadDataMany", culture, filled), files);
    }

    /// <summary>
    /// E5 (rule 3): a question of files as the summary shows it, counted and named: the photos by their time in the business's zone
    /// («2 (las de las 10:22 y 10:34)»), a document by its name, several by their names; none is empty («—»).
    /// </summary>
    public static string? Files(IReadOnlyList<WhatsAppConversationalLoadGoneFile> files, string culture, string timeZoneId)
    {
        if (files.Count == 0) return null;
        if (files.All(file => file.IsPhoto))
        {
            var times = files.Select(file => Time(file, timeZoneId)).ToArray();
            return times.Length == 1 ? Text("LoadPhotosOne", culture, times[0]) : Text("LoadPhotosMany", culture, times.Length, Listed(times, culture));
        }
        var names = files.Select(file => Name(file, culture, timeZoneId)).ToArray();
        return names.Length == 1 ? names[0] : Text("LoadFilesNamed", culture, names.Length, Listed(names, culture));
    }

    /// <summary>A file as a text names it: a photo by its time («la foto de las 10:22»), a document by its name.</summary>
    public static string Name(WhatsAppConversationalLoadGoneFile file, string culture, string timeZoneId) =>
        file.IsPhoto ? Text("LoadPhotoNamed", culture, Time(file, timeZoneId)) : file.Name;

    /// <summary>A file as an option names it: a photo by its time («La de las 10:22»), a document by its name.</summary>
    public static string Title(WhatsAppConversationalLoadGoneFile file, string culture, string timeZoneId) =>
        file.IsPhoto ? Text("LoadPhotoTitle", culture, Time(file, timeZoneId)) : file.Name;

    /// <summary>What a file attached says before the rest of the answer: where it went and, for photos, how many there are.</summary>
    public static string Attached(WhatsAppConversationalLoadFileQuestion question, bool photo, int count, string culture) =>
        !photo ? Text("LoadFileAttached", culture, question.Label)
        : question.MaxFiles > 1 ? Text("LoadPhotoAttachedCount", culture, question.Label, count, question.MaxFiles)
        : Text("LoadPhotoAttached", culture, question.Label);

    /// <summary>A file that no question takes stays in the chat; and a load full of files takes no other.</summary>
    public static string NotTaken(string form, bool photo, string culture) =>
        Text(photo ? "LoadNoPhotoQuestion" : "LoadNoFileQuestion", culture, form);

    public static string LoadFull(string culture) => Text("LoadFilesFull", culture, WhatsAppConversationalLoad.MaxFiles);

    /// <summary>Which question a file goes in, with a question of files as each option.</summary>
    public static IReadOnlyList<WhatsAppConversationalLoadMessage> AskQuestion(string? lead, bool photo, string name, IReadOnlyList<string> labels,
        string culture) =>
        Choose(lead, photo ? Text("LoadAskPhotoQuestion", culture) : Text("LoadAskFileQuestion", culture, Escape(name)), labels, culture);

    /// <summary>A full question that takes one file: replace it, or keep it.</summary>
    public static IReadOnlyList<WhatsAppConversationalLoadMessage> AskReplace(string? lead, string label, string held, string arrived, string culture) =>
        Choose(lead, Text("LoadAskReplace", culture, label, Escape(held), Escape(arrived)), ReplaceOptions(culture), culture);

    /// <summary>A full question that takes more: which to take out for the new one, or not to add it, the last option.</summary>
    public static IReadOnlyList<WhatsAppConversationalLoadMessage> AskRoom(string? lead, string label, IReadOnlyList<string> held, string culture) =>
        Choose(lead, Text("LoadAskRoom", culture, label, held.Count), [.. held, NotAdd(culture)], culture);

    /// <summary>The last option of making room: not adding the file.</summary>
    public static string NotAdd(string culture) => Text("LoadNotAddButton", culture);

    /// <summary>Which file to take out of a question, when the person's words fit more than one.</summary>
    public static IReadOnlyList<WhatsAppConversationalLoadMessage> AskRemove(string? lead, string label, bool photos, IReadOnlyList<string> held,
        string culture) =>
        Choose(lead, Text(photos ? "LoadAskRemovePhoto" : "LoadAskRemove", culture, label), held, culture);

    /// <summary>
    /// Whether to use what a file was read to say, never taken without the yes: one value as «¿Lo uso como *…*?», several one per line.
    /// </summary>
    public static IReadOnlyList<WhatsAppConversationalLoadMessage> AskUse(string? lead, IReadOnlyList<(string Label, string Display)> read, string culture)
    {
        if (read.Count == 1)
        {
            var closing = Text("LoadAskUseOneQuestion", culture, read[0].Label);
            if (closing.Length > ButtonBodyMax) closing = Text("LoadAskUseManyQuestion", culture);
            return Choose(lead, Text("LoadAskUseOne", culture, read[0].Label, Shown(read[0].Display)), UseOptions(1, culture), culture, closing);
        }
        var said = new StringBuilder(Text("LoadAskUseMany", culture));
        foreach (var (label, display) in read) said.Append('\n').Append('*').Append(label).Append(":* ").Append(Shown(display));
        return Choose(lead, said.Append('\n').Append(Text("LoadAskUseManyQuestion", culture)).ToString(), UseOptions(read.Count, culture), culture,
            Text("LoadAskUseManyQuestion", culture));
    }

    /// <summary>The options of a replacement: replace and keep, in the order of their places.</summary>
    public static IReadOnlyList<string> ReplaceOptions(string culture) => [Text("LoadReplaceButton", culture), Text("LoadKeepButton", culture)];

    /// <summary>The options of using what a file says: yes and no, in the order of their places.</summary>
    public static IReadOnlyList<string> UseOptions(int values, string culture) =>
        [Text(values == 1 ? "LoadUseButton" : "LoadUseManyButton", culture), Text("LoadNo", culture)];

    /// <summary>
    /// The titles of the options of a question about a file, as the buttons or the rows say them and a tap is compared with: buttons when
    /// three fit, otherwise a list's rows, each cut to fit with «…» and numbered when two would read the same.
    /// </summary>
    public static IReadOnlyList<string> Titles(IReadOnlyList<string> options)
    {
        if (options.Count <= MaxButtons && options.All(option => option.Length <= ButtonTitleMax)
            && options.Distinct(StringComparer.OrdinalIgnoreCase).Count() == options.Count) return options;
        var fitted = options.Select(option => TruncateTitle(option, RowTitleMax)).ToArray();
        if (fitted.Distinct(StringComparer.OrdinalIgnoreCase).Count() == fitted.Length) return fitted;
        return [.. options.Select((option, place) =>
        {
            var number = (place + 1).ToString(CultureInfo.InvariantCulture) + ". ";
            return number + TruncateTitle(option, RowTitleMax - number.Length);
        })];
    }

    private static string TruncateTitle(string text, int maxLength)
    {
        if (text.Length <= maxLength) return text;
        var limit = maxLength - 1;
        var boundaries = StringInfo.ParseCombiningCharacters(text);
        var end = 0;
        foreach (var boundary in boundaries.Skip(1).Append(text.Length))
        {
            if (boundary > limit) break;
            end = boundary;
        }
        return end == 0 ? "…" : text[..end].TrimEnd() + "…";
    }

    // A question with its options after a lead: in one message when it fits with them, otherwise the lead goes before in texts of its own
    // and, when the question alone does not fit either, it goes whole in texts and a short closing question carries the options.
    private static IReadOnlyList<WhatsAppConversationalLoadMessage> Choose(string? lead, string question, IReadOnlyList<string> options, string culture,
        string? closing = null)
    {
        var titles = Titles(options);
        WhatsAppConversationalLoadMessage Asked(string body) => titles.Count <= MaxButtons && titles.All(title => title.Length <= ButtonTitleMax)
            ? new(body, titles) : new(body, Rows: titles, ListButton: Text("LoadListButton", culture));
        var whole = (lead is null ? "" : lead + "\n\n") + question;
        if (whole.Length <= ButtonBodyMax) return [Asked(whole)];
        if (question.Length <= ButtonBodyMax) return [.. Pieces(lead!).Select(piece => new WhatsAppConversationalLoadMessage(piece)), Asked(question)];
        return [.. Pieces(whole).Select(piece => new WhatsAppConversationalLoadMessage(piece)), Asked(closing ?? question)];
    }

    // «10:22 y 10:34», «a.pdf, b.pdf y c.pdf».
    private static string Listed(string[] items, string culture) =>
        items.Length <= 1 ? string.Concat(items) : string.Join(", ", items[..^1]) + " " + Text("LoadAnd", culture) + " " + items[^1];

    /// <summary>A file's time as the chat shows it, in the business's zone («10:22»).</summary>
    public static string Time(WhatsAppConversationalLoadGoneFile file, string timeZoneId) =>
        TimeZoneInfo.ConvertTimeFromUtc(file.ReceivedAtUtc, TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var zone) ? zone : TimeZoneInfo.Utc)
            .ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// What is missing and the one question asked next, after a lead (the start, «Anotado.» or what was not taken). A question with
    /// buttons or a list that does not fit with them goes in its own message after the text; a text past 4.096 goes on in the next.
    /// </summary>
    public static IReadOnlyList<WhatsAppConversationalLoadMessage> Missing(string? lead, IReadOnlyList<string> missing,
        WhatsAppConversationalLoadAsk ask, string culture)
    {
        var text = (lead is null ? "" : lead + "\n") + Text("LoadMissing", culture, Join(missing, culture));
        var question = Ask(ask, culture);
        var body = text + "\n\n" + question.Body;
        var written = question.Buttons is null && question.Rows is null;
        if (body.Length <= (written ? TextMax : ButtonBodyMax)) return [question with { Body = body }];
        if (written) return [.. Pieces(body).Select(piece => new WhatsAppConversationalLoadMessage(piece))];
        return [.. Pieces(text).Select(piece => new WhatsAppConversationalLoadMessage(piece)), question];
    }

    /// <summary>The summary's three buttons, in the order of their ids: confirm, change and cancel.</summary>
    public static IReadOnlyList<string> SummaryButtons(string culture) =>
        [Text("LoadConfirmButton", culture), Text("LoadChangeButton", culture), Text("LoadCancelButton", culture)];

    private static WhatsAppConversationalLoadMessage Ask(WhatsAppConversationalLoadAsk ask, string culture)
    {
        switch (ask.Kind)
        {
            case WhatsAppConversationalLoadAskKind.YesNo:
                return new(Text("LoadAskYesNo", culture, ask.Label), [Text("LoadYes", culture), Text("LoadNo", culture)]);
            case WhatsAppConversationalLoadAskKind.Options when ask.Options is { Count: > 0 } options:
                if (options.Count <= MaxButtons && options.All(option => option.Length <= ButtonTitleMax))
                    return new(Text("LoadAskOption", culture, ask.Label), options);
                if (options.Count <= MaxRows && options.All(option => option.Length <= RowTitleMax))
                    return new(Text("LoadAskOption", culture, ask.Label), Rows: options, ListButton: Text("LoadListButton", culture));
                return new(Text("LoadAskWords", culture, ask.Label));
            case WhatsAppConversationalLoadAskKind.Options:
                return new(Text("LoadAskWords", culture, ask.Label));
            case WhatsAppConversationalLoadAskKind.File:
                return new(ask.MinFiles > 1 ? Text("LoadAskFilesAtLeast", culture, ask.Label, ask.MinFiles) : Text("LoadAskFile", culture, ask.Label));
            default:
                return new(Text("LoadAskText", culture, ask.Label));
        }
    }

    // «*A*», «*A* y *B*», «*A*, *B* y *C*».
    private static string Join(IReadOnlyList<string> labels, string culture)
    {
        var bold = labels.Select(label => "*" + label + "*").ToArray();
        return bold.Length <= 1 ? string.Concat(bold)
            : string.Join(", ", bold[..^1]) + " " + Text("LoadAnd", culture) + " " + bold[^1];
    }

    private sealed record Block(string? Heading, string Prefix, string Value, string Continued)
    {
        public string Render(bool first) => (Heading is null ? "" : (first ? "" : "\n") + Heading + "\n") + Prefix + Value;
    }

    private static List<Block> Blocks(IReadOnlyList<WhatsAppConversationalLoadLine> lines, string culture)
    {
        var blocks = new List<Block>(lines.Count);
        string? section = null;
        foreach (var line in lines)
        {
            var heading = line.Section is { } opened && opened != section ? "_" + opened + "_" : null;
            section = line.Section;
            var value = new StringBuilder(line.Display is { } display ? Shown(display) : Text("LoadEmpty", culture));
            if (line.IsDefault) value.Append(' ').Append(Text("LoadDefault", culture));
            if (line.Changed) value.Append(' ').Append(Text("LoadChanged", culture));
            if (line.Review)
                value.Append(' ').Append(line.Heard is { } heard ? Text("LoadReviewHeard", culture, Shown(heard)) : Text("LoadReview", culture));
            blocks.Add(new(heading, "*" + line.Label + ":* ", value.ToString(), "*" + line.Label + ":* " + Text("LoadContinued", culture) + " "));
        }
        return blocks;
    }

    // What the person said or the server read, as a value: no mark formats it and every line after the first is indented.
    private static string Shown(string value) => Escape(value)
        .Replace("\r\n", "\n", StringComparison.Ordinal)
        .Replace('\r', '\n')
        .Replace('\u2028', '\n')
        .Replace('\u2029', '\n')
        .Replace("\n", "\n" + Indent, StringComparison.Ordinal);

    internal static string Escape(string text)
    {
        if (text.AsSpan().IndexOfAny("*_~`") < 0) return text;
        var escaped = new StringBuilder(text.Length + 8);
        foreach (var character in text)
        {
            if (character is '*' or '_' or '~' or '`') escaped.Append(Unmarked).Append(character).Append(Unmarked);
            else escaped.Append(character);
        }
        return escaped.ToString();
    }

    // A text in pieces of up to TextMax: at the last line break that fits, or else between words.
    private static List<string> Pieces(string text)
    {
        var pieces = new List<string>();
        var rest = text;
        while (rest.Length > TextMax)
        {
            var end = rest.LastIndexOf('\n', TextMax);
            if (end > 0)
            {
                pieces.Add(rest[..end]);
                rest = rest[(end + 1)..];
                continue;
            }
            var (chunk, next) = Cut(rest, TextMax);
            pieces.Add(chunk);
            rest = next;
        }
        pieces.Add(rest);
        return pieces;
    }

    // The texts of a long summary, each within TextMax with its header: whole questions while they fit, and a question that does not fit
    // alone split between words, going on in the next ones.
    private static List<string> Split(List<Block> blocks, int header, int lead)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        int Room() => TextMax - header - (parts.Count == 0 ? lead : 0);
        void Close()
        {
            parts.Add(current.ToString());
            current.Clear();
        }
        foreach (var block in blocks)
        {
            var text = block.Render(current.Length == 0);
            if (current.Length > 0 && current.Length + 1 + text.Length <= Room())
            {
                current.Append('\n').Append(text);
                continue;
            }
            if (current.Length > 0)
            {
                Close();
                text = block.Render(true);
            }
            if (text.Length <= Room())
            {
                current.Append(text);
                continue;
            }
            // Alone it does not fit: its value goes on in the next messages, split between words.
            var start = block.Render(true)[..^block.Value.Length];
            var rest = block.Value;
            while (true)
            {
                var room = Room() - start.Length;
                if (rest.Length <= room)
                {
                    current.Append(start).Append(rest);
                    break;
                }
                var (chunk, next) = Cut(rest, room);
                current.Append(start).Append(chunk);
                Close();
                rest = next;
                start = block.Continued;
            }
        }
        if (current.Length > 0) Close();
        return parts;
    }

    // The longest beginning of the text within the room, ending at the last space (which neither part keeps) or, in a word longer than
    // the room, at the boundary of a character as a person reads it.
    private static (string Chunk, string Remainder) Cut(string text, int room)
    {
        var boundaries = StringInfo.ParseCombiningCharacters(text);
        var end = 0;
        var space = -1;
        var spaceOutsideBold = -1;
        var openBold = false;
        var cursor = 0;
        foreach (var boundary in boundaries.Skip(1).Append(text.Length))
        {
            if (boundary > room) break;
            for (var index = cursor; index < boundary; index++)
            {
                if (text[index] == '*' && !(index > 0 && text[index - 1] == Unmarked)
                    && !(index + 1 < text.Length && text[index + 1] == Unmarked))
                    openBold = !openBold;
            }
            cursor = boundary;
            end = boundary;
            if (char.IsWhiteSpace(text[boundary - 1]))
            {
                space = boundary - 1;
                if (!openBold) spaceOutsideBold = boundary - 1;
            }
        }
        if (spaceOutsideBold > 0) return (text[..spaceOutsideBold], text[(spaceOutsideBold + 1)..]);
        if (space > 0)
        {
            var left = text[..space];
            var right = text[(space + 1)..];
            return UnclosedBold(left) ? (left + "*", "*" + right) : (left, right);
        }
        if (end == 0) end = boundaries.Length > 1 ? boundaries[1] : text.Length;
        var head = text[..end];
        var tail = text[end..];
        return UnclosedBold(head) && room > 1 ? CutBoldBoundary(text, boundaries, room) : (head, tail);
    }

    private static (string Chunk, string Remainder) CutBoldBoundary(string text, int[] boundaries, int room)
    {
        var end = 0;
        foreach (var boundary in boundaries.Skip(1).Append(text.Length))
        {
            if (boundary > room - 1) break;
            end = boundary;
        }
        if (end == 0) end = boundaries.Length > 1 ? boundaries[1] : text.Length;
        return (text[..end] + "*", "*" + text[end..]);
    }

    private static bool UnclosedBold(string segment)
    {
        var open = false;
        for (var index = 0; index < segment.Length; index++)
        {
            if (segment[index] == '*' && !(index > 0 && segment[index - 1] == Unmarked)
                && !(index + 1 < segment.Length && segment[index + 1] == Unmarked))
                open = !open;
        }
        return open;
    }

    private static string Text(string key, string culture, params object[] values) => WhatsAppConversationalLoadReplyPolicy.Text(key, culture, values);
}
