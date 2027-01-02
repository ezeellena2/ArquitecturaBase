namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Security;

/// <summary>What the shared cache keeps of another database: nothing of it can be read without the key ring of the module.</summary>
internal sealed record ExternalDataEnvelope(string KeyId, byte[] Ciphertext, byte[] Nonce, byte[] Tag);
