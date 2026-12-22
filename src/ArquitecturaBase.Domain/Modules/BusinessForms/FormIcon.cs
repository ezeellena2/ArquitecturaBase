using System.Globalization;
using System.Text;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.BusinessForms;

/// <summary>
/// The icon of a folder, a form or a catalog (IW1-B): one emoji, the same in the app and in the messages of a channel. A folder
/// without one shows <see cref="Folder"/>; a form or a catalog without one shows none.
/// </summary>
public static class FormIcon
{
    public const int MaxLength = 32;
    public const string Folder = "\U0001F4C1";

    /// <summary>A single emoji: one text element that starts with a pictograph or asks to be drawn as an emoji.</summary>
    public static bool IsValid(string? icon)
    {
        if (string.IsNullOrEmpty(icon) || icon.Length > MaxLength || !StorableText.IsStorable(icon)
            || StringInfo.GetNextTextElementLength(icon) != icon.Length) return false;
        var first = Rune.GetRuneAt(icon, 0);
        if (icon.Contains('\u20E3')) return first.IsAscii && (Rune.IsDigit(first) || first.Value is '#' or '*');
        var category = Rune.GetUnicodeCategory(first);
        return category == UnicodeCategory.OtherSymbol ? first.Value >= 0x2190
            : icon.Contains('\uFE0F') && category is (UnicodeCategory.MathSymbol or UnicodeCategory.OtherPunctuation or UnicodeCategory.DashPunctuation);
    }

    /// <summary>Whether <paramref name="icon"/> can replace <paramref name="current"/>, only if that is still the one that was read; null removes it.</summary>
    internal static Result CheckChange(string? current, string? expected, string? icon) =>
        icon is not null && !IsValid(icon) ? FormIconErrors.Invalid
        : expected != current ? FormIconErrors.Changed : Result.Success();
}
