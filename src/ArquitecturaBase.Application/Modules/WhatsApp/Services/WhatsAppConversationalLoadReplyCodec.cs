using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// AB-338, rule 4: the buttons of a load's summary («Confirmar», «Cambiar algo» and «Cancelar») carry the load and its revision
/// (<c>FORM_CONVERSATION:{load}:{revision}:{action}</c>), so only those of the latest summary act.
/// </summary>
public static class WhatsAppConversationalLoadReplyCodec
{
    public const string Prefix = "FORM_CONVERSATION:";
    public const string Confirm = "confirm";
    public const string Change = "change";
    public const string Cancel = "cancel";

    /// <summary>E4: the ids of the options of a load's missing question; a tap reads as its title, a message for the load.</summary>
    public const string AnswerPrefix = "FORM_LOAD_ANSWER:";

    public static string Encode(Guid loadId, long revision, string action)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(loadId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfLessThan(revision, 1);
        if (action is not (Confirm or Change or Cancel)) throw new ArgumentOutOfRangeException(nameof(action));
        return $"{Prefix}{loadId:N}:{revision.ToString(CultureInfo.InvariantCulture)}:{action}";
    }

    public static string FieldHash(Guid fieldId)
    {
        Span<byte> utf8 = stackalloc byte[32];
        Encoding.ASCII.GetBytes(fieldId.ToString("N"), utf8);
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(utf8, digest);
        return Convert.ToHexStringLower(digest[..4]);
    }

    public static string EncodeAnswer(Guid loadId, long revision, Guid fieldId, int place)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(loadId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfLessThan(revision, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(place);
        return $"{AnswerPrefix}{loadId:N}:{revision.ToString(CultureInfo.InvariantCulture)}:{FieldHash(fieldId)}:{place.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>An option of a missing question, <c>FORM_LOAD_ANSWER:{load}:{revision}:{field}:{place}</c>.</summary>
    public static bool TryParseAnswer(string? value, out Guid loadId, out long revision, out string fieldHash, out int place)
    {
        loadId = Guid.Empty;
        revision = 0;
        fieldHash = "";
        place = 0;
        if (value?.StartsWith(AnswerPrefix, StringComparison.Ordinal) != true) return false;
        var parts = value[AnswerPrefix.Length..].Split(':');
        if (parts.Length != 4 || !Guid.TryParseExact(parts[0], "N", out loadId) || loadId == Guid.Empty
            || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out revision) || revision < 1
            || parts[2].Length != 8 || !parts[2].All(ch => ch is (>= '0' and <= '9') or (>= 'a' and <= 'f'))
            || !int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out place) || place < 0)
            return false;
        fieldHash = parts[2];
        return true;
    }

    public static bool TryParse(string? value, out Guid loadId, out long revision, out string action)
    {
        loadId = Guid.Empty;
        revision = 0;
        action = "";
        if (value is null || !value.StartsWith(Prefix, StringComparison.Ordinal) || value.Length < Prefix.Length + 35) return false;
        var content = value.AsSpan(Prefix.Length);
        if (content[32] != ':' || !Guid.TryParseExact(content[..32], "N", out var load) || load == Guid.Empty) return false;
        var rest = content[33..];
        var separator = rest.IndexOf(':');
        if (separator < 1 || !long.TryParse(rest[..separator], NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 1)
            return false;
        var kind = rest[(separator + 1)..].ToString();
        if (kind is not (Confirm or Change or Cancel)) return false;
        loadId = load;
        revision = number;
        action = kind;
        return true;
    }
}
