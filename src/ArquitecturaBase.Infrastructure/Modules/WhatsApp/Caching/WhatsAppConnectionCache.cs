using System.Security.Cryptography;
using System.Text;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations.Caching;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Caching;

/// <summary>
/// Configuración › WhatsApp › Conexión (AB-361, R4): the state Meta answered is shared by every copy of the Api for five minutes, so
/// opening the screen again does not ask Meta; «Volver a comprobar» discards it and asks again. Only a state is kept: a failure of
/// Meta is answered and the next read asks again. With Redis down, the screen asks Meta, as before.
/// </summary>
internal sealed class WhatsAppConnectionCache(RedisCache cache, IWhatsAppConnectionClient client, IOptions<WhatsAppOptions> options,
    IOptions<LoginCodeHashOptions> hashing, IPublicOrigin publicOrigin, ILogger<WhatsAppConnectionCache> logger) : IWhatsAppConnectionCache
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    private static long lastWarning;

    public async Task<Result<WhatsAppConnectionStatusResponse>> ReadAsync(bool refresh, CancellationToken cancellationToken)
    {
        var key = Key();
        var attempt = new ReadAttempt();
        try
        {
            if (refresh)
            {
                await cache.RemoveAsync(key, cancellationToken);
            }

            var status = await cache.GetOrCreateInOwnScopeAsync<IWhatsAppConnectionClient, ReadAttempt, WhatsAppConnectionStatusResponse?>(
                key, attempt, static (provider, state, token) => state.ReadAsync(provider, token), Lifetime,
                keep: static value => value is not null, cancellationToken);
            return attempt.Response ?? (status is null
                ? Result.Failure<WhatsAppConnectionStatusResponse>(WhatsAppConnectionErrors.MetaUnavailable) : Result.Success(status));
        }
        catch (RedisCache.FillWaitTimeoutException)
        {
            // M12: Redis answered. Another check of Meta was in progress, or this one, which the wait cut: Meta is not called again.
            return attempt.Response ?? Result.Failure<WhatsAppConnectionStatusResponse>(WhatsAppConnectionErrors.MetaUnavailable);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            cancellationToken.ThrowIfCancellationRequested();
            WhatsAppCacheLog.Fallback(logger, ref lastWarning, "connection", exception);
            // If publishing fails after Meta answered, the answer still serves this request.
            if (attempt.Response is { } completed) return completed;
            if (attempt.Started) return WhatsAppConnectionErrors.MetaUnavailable;
            return await client.ReadAsync(cancellationToken);
        }
    }

    // The number and its business account, as the screen shows them, and an HMAC of everything else the check depends on (the
    // credentials, the app, the Graph version, the templates and the public origin): a new token, or a copy of the Api with another
    // configuration, checks again instead of showing what Meta answered to the previous one.
    private RedisCacheKey Key()
    {
        var settings = options.Value;
        var configuration = string.Join('\n', settings.PhoneNumberId, settings.WabaId, settings.AccessToken, settings.AppSecret,
            settings.VerifyToken, settings.MetaAppId, settings.GraphApiVersion, settings.Templates?.LoginCode, settings.Templates?.Invitation,
            publicOrigin.Value?.AbsoluteUri);
        var secret = Convert.FromBase64String(hashing.Value.HashKey);
        try
        {
            var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, info: "whatsapp-connection-key-v1"u8.ToArray());
            try
            {
                var fingerprint = Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(configuration)));
                return new($"whatsapp:connection:{Part(settings.WabaId)}:{Part(settings.PhoneNumberId)}:{fingerprint}:v1");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    private static string Part(string? value) => string.IsNullOrWhiteSpace(value) ? "none" : Uri.EscapeDataString(value.Trim());

    private sealed class ReadAttempt
    {
        public bool Started { get; private set; }
        public Result<WhatsAppConnectionStatusResponse>? Response { get; private set; }

        public async Task<WhatsAppConnectionStatusResponse?> ReadAsync(IWhatsAppConnectionClient provider, CancellationToken cancellationToken)
        {
            Started = true;
            var result = await provider.ReadAsync(cancellationToken);
            Response = result;
            return result.IsSuccess ? result.Value : null;
        }
    }
}
