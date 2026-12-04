namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// Buttons of a proposed support request (<c>SUPPORT_REQUEST:</c>) and of its missing-kind question (<c>SUPPORT_KIND:</c>), so only
/// the latest proposal's buttons act and a kind tap continues its own operation.
/// </summary>
public static class WhatsAppAssistantSupportReplyCodec
{
    public const string Prefix = "SUPPORT_REQUEST:";
    public const string KindPrefix = "SUPPORT_KIND:";
    public const string Create = "create";
    public const string Change = "change";
    public const string Problem = "problem";
    public const string Improvement = "improvement";

    public static string Encode(Guid requestId, Guid proposalId, string action)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(requestId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(proposalId, Guid.Empty);
        if (action is not (Create or Change)) throw new ArgumentOutOfRangeException(nameof(action));
        return $"{Prefix}{requestId:N}:{proposalId:N}:{action}";
    }

    public static bool TryParse(string? value, out Guid requestId, out Guid proposalId, out string action)
    {
        requestId = Guid.Empty;
        proposalId = Guid.Empty;
        action = "";
        if (value is null || !value.StartsWith(Prefix, StringComparison.Ordinal) || value.Length < Prefix.Length + 66) return false;
        var content = value.AsSpan(Prefix.Length);
        var kind = content[66..].ToString();
        if (content[32] != ':' || content[65] != ':'
            || kind is not (Create or Change)
            || !Guid.TryParseExact(content[..32], "N", out var request)
            || !Guid.TryParseExact(content.Slice(33, 32), "N", out var proposal)
            || request == Guid.Empty
            || proposal == Guid.Empty)
        {
            return false;
        }

        requestId = request;
        proposalId = proposal;
        action = kind;
        return true;
    }

    public static string EncodeKind(Guid requestId, string kind)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(requestId, Guid.Empty);
        if (kind is not (Problem or Improvement)) throw new ArgumentOutOfRangeException(nameof(kind));
        return $"{KindPrefix}{requestId:N}:{kind}";
    }

    public static bool TryParseKind(string? value, out Guid requestId, out string kind)
    {
        requestId = Guid.Empty;
        kind = "";
        if (value is null || !value.StartsWith(KindPrefix, StringComparison.Ordinal) || value.Length < KindPrefix.Length + 34) return false;
        var content = value.AsSpan(KindPrefix.Length);
        var parsedKind = content[33..].ToString();
        if (content[32] != ':'
            || parsedKind is not (Problem or Improvement)
            || !Guid.TryParseExact(content[..32], "N", out var request)
            || request == Guid.Empty)
        {
            return false;
        }

        requestId = request;
        kind = parsedKind;
        return true;
    }
}
