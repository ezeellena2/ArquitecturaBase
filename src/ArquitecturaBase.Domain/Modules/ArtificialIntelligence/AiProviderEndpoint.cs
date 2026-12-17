using System.Net;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

/// <summary>
/// ADR 0046: the destination of a connection, by its text only. Model Studio takes one of the regions its documentation publishes for the
/// OpenAI-compatible mode (its keys belong to one region); a compatible service takes an HTTPS URL without credentials, query or fragment
/// whose host is a public name. The other providers have a fixed destination and take none. Resolving the name and refusing a private
/// address at each connection is Infrastructure's.
/// </summary>
public static class AiProviderEndpoint
{
    public const int MaximumLength = 300;

    public static IReadOnlyList<string> ModelStudioRegions { get; } = ["ap-southeast-1", "cn-beijing", "cn-hongkong"];

    public static bool Requires(AiProvider provider) => provider is AiProvider.AlibabaModelStudio or AiProvider.OpenAICompatible;

    public static Result<string?> Normalize(AiProvider provider, string? endpoint)
    {
        var text = string.IsNullOrWhiteSpace(endpoint) ? null : endpoint.Trim();
        return provider switch
        {
            AiProvider.AlibabaModelStudio => text is not null && ModelStudioRegions.Contains(text, StringComparer.Ordinal)
                ? Result.Success<string?>(text) : AiConnectionErrors.RegionInvalid,
            AiProvider.OpenAICompatible => NormalizeUrl(text) is { } url ? Result.Success<string?>(url) : AiConnectionErrors.EndpointInvalid,
            _ => text is null ? Result.Success<string?>(null) : AiConnectionErrors.EndpointNotAllowed,
        };
    }

    private static string? NormalizeUrl(string? text)
    {
        if (text is null || text.Length > MaximumLength || text.Any(char.IsControl) || text.Contains(' ', StringComparison.Ordinal)
            || !Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0
            || uri.Query.Length != 0 || uri.Fragment.Length != 0 || !IsPublicName(uri.IdnHost)) return null;
        var path = uri.AbsolutePath.TrimEnd('/');
        var port = uri.IsDefaultPort ? "" : $":{uri.Port}";
        var normalized = $"https://{uri.IdnHost.ToLowerInvariant()}{port}{path}";
        return normalized.Length <= MaximumLength ? normalized : null;
    }

    // An address literal, a single label or a local suffix never names a public service.
    private static bool IsPublicName(string host) =>
        host.Length is > 3 and <= 253 && !IPAddress.TryParse(host.Trim('[', ']'), out _) && host.Contains('.', StringComparison.Ordinal)
        && !host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) && !host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
        && !host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase) && !host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase)
        && !host.EndsWith(".home.arpa", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The model identifier a connection keeps: up to 150 characters, starting with a letter, a digit, «@» or an OpenRouter «~» prefix, then letters, digits and
/// <c>. _ : / @ + -</c>, never spaces or controls. Gemini lists its models as <c>models/&lt;id&gt;</c>; the connection keeps the id.
/// </summary>
public static class AiModelIdentifier
{
    public const int MaximumLength = 150;

    public static bool IsValid(string? model) => model is { Length: > 0 and <= MaximumLength }
        && (char.IsAsciiLetterOrDigit(model[0]) || model[0] == '@'
            || model[0] == '~' && model.Length > 1 && char.IsAsciiLetterOrDigit(model[1]))
        && model.Skip(1).All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or ':' or '/' or '@' or '+' or '-');

    public static string Normalize(AiProvider provider, string model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var trimmed = model.Trim();
        return provider == AiProvider.Gemini && trimmed.StartsWith("models/", StringComparison.Ordinal) ? trimmed["models/".Length..] : trimmed;
    }
}
