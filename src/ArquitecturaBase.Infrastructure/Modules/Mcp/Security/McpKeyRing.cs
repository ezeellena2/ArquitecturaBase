using System.Security.Cryptography;
using System.Text;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Integrations;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.Mcp.Security;

internal sealed class McpKeyRing(IOptions<McpSecretProtectionOptions> options) : IMcpSecretProtector
{
    public string Protect(Guid connectionId, string value)
    {
        var settings = options.Value;
        var key = Convert.FromBase64String(settings.Keys[settings.ActiveKeyId]);
        var plain = Encoding.UTF8.GetBytes(value);
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var tag = new byte[16];
            var cipher = new byte[plain.Length];
            using var aes = new AesGcm(key, tag.Length);
            aes.Encrypt(nonce, plain, cipher, tag, AssociatedData(connectionId, settings.ActiveKeyId));
            return string.Join('.', "1", settings.ActiveKeyId, Convert.ToBase64String(nonce),
                Convert.ToBase64String(tag), Convert.ToBase64String(cipher));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public string? Reveal(Guid connectionId, string? value)
    {
        var fields = value?.Split('.');
        if (fields is not ["1", var keyId, var nonce, var tag, var cipher] || !options.Value.Keys.TryGetValue(keyId, out var encodedKey))
        {
            return null;
        }

        var key = Convert.FromBase64String(encodedKey);
        byte[]? plain = null;
        try
        {
            var ciphertext = Convert.FromBase64String(cipher);
            plain = new byte[ciphertext.Length];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(Convert.FromBase64String(nonce), ciphertext, Convert.FromBase64String(tag), plain, AssociatedData(connectionId, keyId));
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception error) when (error is CryptographicException or FormatException or ArgumentException)
        {
            return null;
        }
        finally
        {
            if (plain is not null)
            {
                CryptographicOperations.ZeroMemory(plain);
            }

            CryptographicOperations.ZeroMemory(key);
        }
    }

    private byte[] AssociatedData(Guid connectionId, string keyId) =>
        Encoding.UTF8.GetBytes($"ArquitecturaBase.Mcp|1|{options.Value.InstallationId}|{keyId}|{connectionId:D}");
}
