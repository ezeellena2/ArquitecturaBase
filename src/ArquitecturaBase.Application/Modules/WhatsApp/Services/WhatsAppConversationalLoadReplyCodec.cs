using System.Globalization;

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
