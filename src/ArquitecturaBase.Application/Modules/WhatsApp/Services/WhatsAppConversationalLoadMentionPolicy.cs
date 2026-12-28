using System.Globalization;
using System.Text;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal static class WhatsAppConversationalLoadMentionPolicy
{
    public static (Dictionary<Guid, string> Heard, HashSet<Guid> Literal) Words(WhatsAppConversationalLoadProposalPayload payload, string? said)
    {
        var heard = payload.Changes.Where(change => !string.IsNullOrWhiteSpace(change.Heard))
            .ToDictionary(change => change.FieldId, change => change.Heard!.Trim());
        // CC-D4 (decision of 2026-12-14): the words are repeated only when they are, as written, in what the person said.
        var literal = heard.Where(pair => said is not null && said.Contains(pair.Value, StringComparison.Ordinal)).Select(pair => pair.Key).ToHashSet();
        return (heard, literal);
    }

    private static string Normalize(string text) => text.Trim().TrimEnd('.', '!');

    public static bool ContainsValue(string? said, string shown)
    {
        if (string.IsNullOrWhiteSpace(said)) return false;
        var foldedSaid = Fold(said);
        var foldedShown = Fold(Normalize(shown));
        if (foldedShown.Length == 0) return false;
        if (ContainsWholePhrase(foldedSaid, foldedShown)) return true;
        var plainDigits = PlainNumber(foldedShown);
        return plainDigits is not null && ContainsWholePhrase(foldedSaid, plainDigits);
    }

    private static bool ContainsWholePhrase(string text, string phrase)
    {
        var start = 0;
        while ((start = text.IndexOf(phrase, start, StringComparison.Ordinal)) >= 0)
        {
            var end = start + phrase.Length;
            var wordBefore = char.IsLetterOrDigit(phrase[0]) && start > 0 && char.IsLetterOrDigit(text[start - 1]);
            var wordAfter = char.IsLetterOrDigit(phrase[^1]) && end < text.Length && char.IsLetterOrDigit(text[end]);
            var numBefore = char.IsDigit(phrase[0]) && start > 0
                && (text[start - 1] == '-' || text[start - 1] is ':' or '/' or '.' or ',' && start >= 2 && char.IsDigit(text[start - 2]));
            var numAfter = char.IsDigit(phrase[^1]) && end < text.Length
                && text[end] is ':' or '/' or '.' or ',' or '-' && end + 1 < text.Length && char.IsDigit(text[end + 1]);
            if (!wordBefore && !wordAfter && !numBefore && !numAfter && !(phrase == "no" && FollowedBySe(text, end))) return true;
            start++;
        }
        return false;
    }

    // «No sé» in the message is not the person answering «No» to a yes/no question of the file.
    private static bool FollowedBySe(string text, int index)
    {
        var cursor = index;
        while (cursor < text.Length && text[cursor] is ' ' or '\t') cursor++;
        return cursor + 2 <= text.Length && text[cursor] == 's' && text[cursor + 1] == 'e'
            && (cursor + 2 == text.Length || !char.IsLetterOrDigit(text[cursor + 2]));
    }

    private static string? PlainNumber(string foldedShown)
    {
        var trimmed = foldedShown.TrimStart('$', ' ').Trim();
        if (trimmed.Length == 0 || !trimmed.All(ch => char.IsDigit(ch) || ch is '.' or ',')) return null;
        if (trimmed.EndsWith(",00", StringComparison.Ordinal) || trimmed.EndsWith(".00", StringComparison.Ordinal))
            trimmed = trimmed[..^3];
        var digits = string.Concat(trimmed.Where(char.IsDigit));
        return digits.Length > 0 && digits != foldedShown ? digits : null;
    }

    private static string Fold(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.ToLowerInvariant(ch));
        return builder.ToString();
    }
}
