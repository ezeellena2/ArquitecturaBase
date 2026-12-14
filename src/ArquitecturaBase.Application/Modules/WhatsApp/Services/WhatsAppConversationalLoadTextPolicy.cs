using System.Globalization;
using System.Text;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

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

    // A zero-width space on each side of a mark leaves it without the word boundary WhatsApp needs to format.
    private const char Unmarked = '\u200B';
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
        var filled = lines.Count(line => line.Display is not null);
        messages.Add(new(filled == 1 ? Text("LoadSummaryQuestionOne", culture, form) : Text("LoadSummaryQuestion", culture, form, filled), buttons));
        return messages;
    }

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
                return new(Text("LoadAskFile", culture, ask.Label));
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
                value.Append(' ').Append(line.Heard is { } heard ? Text("LoadReviewHeard", culture, Escape(heard)) : Text("LoadReview", culture));
            blocks.Add(new(heading, "*" + line.Label + ":* ", value.ToString(), "*" + line.Label + ":* " + Text("LoadContinued", culture) + " "));
        }
        return blocks;
    }

    // What the person said or the server read, as a value: no mark formats it and every line after the first is indented.
    private static string Shown(string value) => Escape(value).Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\n" + Indent, StringComparison.Ordinal);

    private static string Escape(string text)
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
        foreach (var boundary in boundaries.Skip(1).Append(text.Length))
        {
            if (boundary > room) break;
            end = boundary;
            if (char.IsWhiteSpace(text[boundary - 1])) space = boundary - 1;
        }
        if (space > 0) return (text[..space], text[(space + 1)..]);
        if (end == 0) end = boundaries.Length > 1 ? boundaries[1] : text.Length;
        return (text[..end], text[end..]);
    }

    private static string Text(string key, string culture, params object[] values) => WhatsAppConversationalLoadReplyPolicy.Text(key, culture, values);
}
