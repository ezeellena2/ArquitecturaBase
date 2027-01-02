using System.Security;
using System.Security.Cryptography;
using System.Text;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Security;

internal sealed class ExternalDatabasesKeyRing(IOptions<ExternalDatabasesSecretProtectionOptions> options)
    : IExternalDatabasePasswordProtector
{
    public ExternalDatabasePassword Protect(Guid id, string password)
    {
        var settings = options.Value;
        var key = Convert.FromBase64String(settings.Keys[settings.ActiveKeyId]);
        var plain = Encoding.UTF8.GetBytes(password);
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var tag = new byte[16];
            var cipher = new byte[plain.Length];
            using var aes = new AesGcm(key, tag.Length);
            aes.Encrypt(nonce, plain, cipher, tag, AssociatedData(id, settings.ActiveKeyId));
            return new ExternalDatabasePassword(settings.ActiveKeyId, cipher, nonce, tag);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public SecureString? Open(Guid id, ExternalDatabasePassword password)
    {
        if (!options.Value.Keys.TryGetValue(password.KeyId, out var encodedKey))
        {
            return null;
        }

        var key = Convert.FromBase64String(encodedKey);
        var plain = new byte[password.Ciphertext.Length];
        Span<char> characters = stackalloc char[128];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(password.Nonce, password.Ciphertext, password.Tag, plain, AssociatedData(id, password.KeyId));
            var length = Encoding.UTF8.GetChars(plain, characters);
            var credential = new SecureString();
            foreach (var character in characters[..length])
            {
                credential.AppendChar(character);
            }

            credential.MakeReadOnly();
            return credential;
        }
        catch (CryptographicException)
        {
            return null;
        }
        finally
        {
            characters.Clear();
            CryptographicOperations.ZeroMemory(plain);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>What was read from another database, for the shared cache. It only opens with the same <paramref name="context"/>.</summary>
    public ExternalDataEnvelope Seal(string context, ReadOnlySpan<byte> plain)
    {
        var settings = options.Value;
        var key = Convert.FromBase64String(settings.Keys[settings.ActiveKeyId]);
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var tag = new byte[16];
            var cipher = new byte[plain.Length];
            using var aes = new AesGcm(key, tag.Length);
            aes.Encrypt(nonce, plain, cipher, tag, AssociatedData("cache|" + context, settings.ActiveKeyId));
            return new ExternalDataEnvelope(settings.ActiveKeyId, cipher, nonce, tag);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Null when it was sealed with a key that is gone, for something else, or was changed.</summary>
    public byte[]? Unseal(string context, ExternalDataEnvelope envelope)
    {
        if (!options.Value.Keys.TryGetValue(envelope.KeyId, out var encodedKey))
        {
            return null;
        }

        var key = Convert.FromBase64String(encodedKey);
        var plain = new byte[envelope.Ciphertext.Length];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(envelope.Nonce, envelope.Ciphertext, envelope.Tag, plain, AssociatedData("cache|" + context, envelope.KeyId));
            return plain;
        }
        catch (CryptographicException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private byte[] AssociatedData(Guid id, string keyId) => AssociatedData(id.ToString("D"), keyId);

    private byte[] AssociatedData(string context, string keyId) =>
        Encoding.UTF8.GetBytes($"ArquitecturaBase.ExternalDatabases|1|{options.Value.InstallationId}|{keyId}|{context}");
}
