using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Registry;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Registry;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Modules.Arca.Connection.Security;

namespace ArquitecturaBase.Infrastructure.Modules.Arca.Registry;

/// <summary>
/// El padrón guarda durante diez minutos un sobre autenticado para la instalación, conexión y CUIT consultada.
/// La clave lógica identifica la conexión y lleva el HMAC de la CUIT. La fábrica consulta y cifra en su propio scope.
/// </summary>
internal sealed class ArcaRegistryCache(RedisCache cache, ArcaKeyRing ring, IArcaRegistryClient client) : IArcaRegistryCache
{
    private static readonly TimeSpan Expiration = TimeSpan.FromMinutes(10);
    private readonly byte[] identifierKey = ring.DeriveKey("arca-registry-key-v1");

    public async Task<ArcaServiceReply<ArcaRegistryPerson>> FindPersonAsync(ArcaServiceSession session, string cuit, CancellationToken cancellationToken)
    {
        try
        {
            var connectionId = session.Certificate.ConnectionId;
            var reply = await cache.GetOrCreateInOwnScopeAsync<EncryptedReader, (ArcaServiceSession Session, string Cuit), ArcaServiceReply<ProtectedArcaRegistryPerson>>(
                RegistryKey(connectionId, cuit), (session, cuit),
                static (reader, state, ct) => reader.FindPersonAsync(state.Session, state.Cuit, ct),
                Expiration, static stored => stored is { Status: ArcaServiceCheckStatus.Ready, Value: not null }, cancellationToken);

            if (reply.Value is null) return new ArcaServiceReply<ArcaRegistryPerson>(reply.Status, null, reply.FailureCode);

            var person = UnprotectPerson(connectionId, cuit, reply.Value);
            return person is null
                ? await client.FindPersonAsync(session.Certificate, session.Ticket, cuit, cancellationToken)
                : new ArcaServiceReply<ArcaRegistryPerson>(ArcaServiceCheckStatus.Ready, person, null);
        }
        catch (TimeoutException)
        {
            // H13: waiting for another one that asks ARCA the same CUIT ran out: ARCA did not answer in time.
            return ArcaServiceReply.Failed<ArcaRegistryPerson>(ArcaServiceCheckStatus.Unavailable);
        }
    }

    private RedisCacheKey RegistryKey(Guid connectionId, string cuit)
    {
        var hash = Convert.ToHexStringLower(HMACSHA256.HashData(identifierKey, Encoding.UTF8.GetBytes(cuit)));
        return new RedisCacheKey($"arca:registry:person:{connectionId:N}:{hash}:v2");
    }

    private static string ProtectionContext(Guid connectionId, string cuit) => $"registry-person|{connectionId:N}|{cuit}";

    private ArcaRegistryPerson? UnprotectPerson(Guid connectionId, string cuit, ProtectedArcaRegistryPerson protectedPerson)
    {
        var plain = ring.Unprotect(ProtectionContext(connectionId, cuit), protectedPerson.Ciphertext);
        if (plain is null) return null;
        try { return JsonSerializer.Deserialize<ArcaRegistryPerson>(plain); }
        catch (JsonException) { return null; }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    internal sealed class EncryptedReader(IArcaRegistryClient client, ArcaKeyRing ring)
    {
        public async Task<ArcaServiceReply<ProtectedArcaRegistryPerson>> FindPersonAsync(ArcaServiceSession session, string cuit,
            CancellationToken cancellationToken)
        {
            var reply = await client.FindPersonAsync(session.Certificate, session.Ticket, cuit, cancellationToken);
            if (reply.Value is null) return new ArcaServiceReply<ProtectedArcaRegistryPerson>(reply.Status, null, reply.FailureCode);

            var plain = JsonSerializer.SerializeToUtf8Bytes(reply.Value);
            try
            {
                var ciphertext = ring.Protect(ProtectionContext(session.Certificate.ConnectionId, cuit), plain);
                return new ArcaServiceReply<ProtectedArcaRegistryPerson>(reply.Status, new(ciphertext), reply.FailureCode);
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
    }

    internal sealed record ProtectedArcaRegistryPerson(string Ciphertext);
}
