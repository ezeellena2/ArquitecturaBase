using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.Arca.Connection.Security;

internal sealed class ArcaKeyRing(IOptions<ArcaSecretProtectionOptions> options)
{
    private string ActiveKeyId => options.Value.ActiveKeyId;
    private string InstallationId => options.Value.InstallationId;

    public byte[] DeriveKey(string purpose)
    {
        var key = RequireKey(ActiveKeyId);
        try
        {
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, key, 32, Encoding.UTF8.GetBytes(InstallationId), Encoding.UTF8.GetBytes(purpose));
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public string Protect(string context, ReadOnlySpan<byte> plain)
    {
        var keyId = ActiveKeyId;
        var key = RequireKey(keyId);
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var tag = new byte[16];
            var cipher = new byte[plain.Length];
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(nonce, plain, cipher, tag, AssociatedData(keyId, context));
            return string.Join('.', "1", keyId, Convert.ToBase64String(nonce), Convert.ToBase64String(tag), Convert.ToBase64String(cipher));
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public byte[]? Unprotect(string context, string? protectedValue)
    {
        if (string.IsNullOrEmpty(protectedValue)) return null;

        byte[]? key = null;
        byte[]? plain = null;
        try
        {
            var parts = protectedValue.Split('.');
            if (parts.Length != 5 || parts[0] != "1") return null;
            key = Find(parts[1]);
            if (key is null) return null;
            var cipher = Convert.FromBase64String(parts[4]);
            plain = new byte[cipher.Length];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(Convert.FromBase64String(parts[2]), cipher, Convert.FromBase64String(parts[3]), plain,
                AssociatedData(parts[1], context));
            var result = plain;
            plain = null;
            return result;
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or ArgumentException) { return null; }
        finally
        {
            if (key is not null) CryptographicOperations.ZeroMemory(key);
            if (plain is not null) CryptographicOperations.ZeroMemory(plain);
        }
    }

    private byte[] RequireKey(string keyId) => Find(keyId) ?? throw new InvalidOperationException("The active ARCA encryption key is unavailable.");

    private byte[]? Find(string keyId) => options.Value.Keys.TryGetValue(keyId, out var value) ? Convert.FromBase64String(value) : null;

    private byte[] AssociatedData(string keyId, string context) =>
        Encoding.UTF8.GetBytes($"ArquitecturaBase.Arca|1|{InstallationId}|{keyId}|{context}");
}
