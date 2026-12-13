using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Registry;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Registry;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Modules.Arca.Connection.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.Arca.Registry;

/// <summary>
/// El padrón guarda durante diez minutos un sobre autenticado para la instalación, conexión y CUIT consultada.
/// La clave lógica identifica la conexión y lleva el HMAC de la CUIT. La fábrica consulta y cifra en su propio scope.
/// </summary>
internal sealed partial class ArcaRegistryCache(RedisCache cache, ArcaKeyRing ring, IServiceScopeFactory scopes,
    ILogger<ArcaRegistryCache> logger) : IArcaRegistryCache
{
    private static readonly TimeSpan Expiration = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan WarningWindow = TimeSpan.FromMinutes(1);
    private long lastRedisWarning;
    private readonly byte[] identifierKey = ring.DeriveKey("arca-registry-key-v1");

    public async Task<Result<ArcaServiceReply<ArcaRegistryPerson>>> FindPersonAsync(Guid connectionId, string cuit, bool isBackground,
        CancellationToken cancellationToken)
    {
        var attempt = new LookupAttempt(connectionId, cuit, isBackground);
        ArcaServiceReply<ProtectedArcaRegistryPerson>? stored = null;
        try
        {
            stored = await cache.GetOrCreateInOwnScopeAsync<EncryptedReader, LookupAttempt, ArcaServiceReply<ProtectedArcaRegistryPerson>?>(
                RegistryKey(connectionId, cuit), attempt, static (reader, state, ct) => reader.FindPersonAsync(state, ct),
                Expiration, static reply => reply is { Status: ArcaServiceCheckStatus.Ready, Value: not null }, cancellationToken);
        }
        catch (RedisCache.FillWaitTimeoutException)
        {
            // M12: another lookup was in progress, or this one, which the wait cut after ARCA may have answered.
            if (attempt.Response is { } answered) return answered;
            return ArcaServiceReply.Failed<ArcaRegistryPerson>(ArcaServiceCheckStatus.Unavailable);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            cancellationToken.ThrowIfCancellationRequested();
            // The factory may have sent the lookup before its deadline. Do not repeat that call.
            if (attempt.Started && attempt.Response is null)
                return ArcaServiceReply.Failed<ArcaRegistryPerson>(ArcaServiceCheckStatus.Unavailable);

            WarnRedisUnavailable(exception);
        }

        // A failed publish must not discard or repeat a response already obtained from ARCA.
        if (attempt.Response is { } completed) return completed;
        if (stored?.Value is { } envelope && UnprotectPerson(connectionId, cuit, envelope) is { } person)
            return ArcaServiceReply.Ready(person);

        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IArcaRegistryLookup>().FindAsync(connectionId, cuit, isBackground, cancellationToken);
    }

    private void WarnRedisUnavailable(Exception exception)
    {
        var previous = Interlocked.Read(ref lastRedisWarning);
        var now = Stopwatch.GetTimestamp();
        if ((previous == 0 || Stopwatch.GetElapsedTime(previous, now) >= WarningWindow)
            && Interlocked.CompareExchange(ref lastRedisWarning, now, previous) == previous)
            RedisUnavailable(logger, exception);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis did not respond during a registry lookup. The response comes directly from ARCA.")]
    private static partial void RedisUnavailable(ILogger logger, Exception exception);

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

    internal sealed class EncryptedReader(IArcaRegistryLookup lookup, ArcaKeyRing ring)
    {
        public async Task<ArcaServiceReply<ProtectedArcaRegistryPerson>?> FindPersonAsync(LookupAttempt attempt, CancellationToken cancellationToken)
        {
            attempt.Started = true;
            var result = await lookup.FindAsync(attempt.ConnectionId, attempt.Cuit, attempt.IsBackground, cancellationToken);
            attempt.Response = result;
            if (result.IsFailure || result.Value is not { Status: ArcaServiceCheckStatus.Ready, Value: { } person }) return null;

            var plain = JsonSerializer.SerializeToUtf8Bytes(person);
            try
            {
                var ciphertext = ring.Protect(ProtectionContext(attempt.ConnectionId, attempt.Cuit), plain);
                return ArcaServiceReply.Ready(new ProtectedArcaRegistryPerson(ciphertext));
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
    }

    // Request-local result survives transport errors after the factory ran. Redis receives only the protected reply.
    internal sealed class LookupAttempt(Guid connectionId, string cuit, bool isBackground)
    {
        public Guid ConnectionId { get; } = connectionId;
        public string Cuit { get; } = cuit;
        public bool IsBackground { get; } = isBackground;
        public bool Started { get; set; }
        public Result<ArcaServiceReply<ArcaRegistryPerson>>? Response { get; set; }
    }

    internal sealed record ProtectedArcaRegistryPerson(string Ciphertext);
}
