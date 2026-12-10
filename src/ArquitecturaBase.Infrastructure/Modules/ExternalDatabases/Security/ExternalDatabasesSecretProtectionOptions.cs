using System.Security.Cryptography;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Security;

internal sealed record ExternalDatabasesSecretProtectionOptions
{
    public string InstallationId { get; init; } = "";
    public string ActiveKeyId { get; init; } = "";
    public Dictionary<string, string> Keys { get; init; } = new(StringComparer.Ordinal);

    public override string ToString() => "ExternalDatabasesSecretProtectionOptions { [REDACTED] }";

    public bool IsValid() => !string.IsNullOrWhiteSpace(InstallationId) && InstallationId.Length <= 100 &&
        Keys.ContainsKey(ActiveKeyId) && Keys.All(entry => entry.Key.Length is > 0 and <= 32 &&
            entry.Key.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') && IsValidKey(entry.Value));

    private static bool IsValidKey(string key)
    {
        Span<byte> bytes = stackalloc byte[32];
        var valid = Convert.TryFromBase64String(key, bytes, out var length) && length == bytes.Length;
        CryptographicOperations.ZeroMemory(bytes);
        return valid;
    }
}
