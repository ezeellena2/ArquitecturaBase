namespace ArquitecturaBase.Domain.Modules.ExternalDatabases;

public sealed record ExternalDatabasePassword(string KeyId, byte[] Ciphertext, byte[] Nonce, byte[] Tag)
{
    public override string ToString() => "ExternalDatabasePassword { [REDACTED] }";
}
