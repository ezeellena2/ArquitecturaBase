using System.Security.Cryptography;
using System.Text;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Security;
internal sealed class AesGcmAiSecretProtector(AiKeyRing ring) : IAiSecretProtector
{
    public string Protect(AiCredentialScope scope, string apiKey)
    {
        var keyId = ring.ActiveKeyId;
        var key = ring.Find(keyId) ?? throw new InvalidOperationException("The active encryption key is unavailable.");
        var plain = Encoding.UTF8.GetBytes(apiKey);
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var tag = new byte[16];
            var cipher = new byte[plain.Length];
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(nonce, plain, cipher, tag, AssociatedData(keyId, scope));
            return string.Join('.', "1", keyId, Convert.ToBase64String(nonce), Convert.ToBase64String(tag), Convert.ToBase64String(cipher));
        }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(plain); }
    }
    public string? Unprotect(AiCredentialScope scope, string protectedApiKey) => Decrypt(scope, protectedApiKey, plain => Encoding.UTF8.GetString(plain));

    // I7, review: probing decrypts into a buffer that is cleared, without building a string with the key that could not be.
    public bool CanUnprotect(AiCredentialScope scope, string protectedApiKey) => Decrypt(scope, protectedApiKey, _ => true);

    private T? Decrypt<T>(AiCredentialScope scope, string protectedApiKey, Func<byte[], T> read)
    {
        byte[]? key = null;
        byte[]? plain = null;
        try
        {
            var parts = protectedApiKey.Split('.');
            if (parts.Length != 5 || parts[0] != "1") return default;
            key = ring.Find(parts[1]);
            if (key is null) return default;
            var cipher = Convert.FromBase64String(parts[4]);
            plain = new byte[cipher.Length];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(Convert.FromBase64String(parts[2]), cipher, Convert.FromBase64String(parts[3]), plain, AssociatedData(parts[1], scope));
            return read(plain);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException) { return default; }
        finally
        {
            if (key is not null) CryptographicOperations.ZeroMemory(key);
            if (plain is not null) CryptographicOperations.ZeroMemory(plain);
        }
    }
    // ADR 0046: a key with a destination (a region or a URL) is bound to it too; one without keeps the data it always had, so the keys
    // saved before still read.
    private byte[] AssociatedData(string keyId, AiCredentialScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var destination = scope.Endpoint is null ? "" : $"|endpoint:{scope.Endpoint}";
        return Encoding.UTF8.GetBytes($"ArquitecturaBase.AI|1|{ring.InstallationId}|{keyId}|api-key|{scope.Provider}{destination}");
    }
}
