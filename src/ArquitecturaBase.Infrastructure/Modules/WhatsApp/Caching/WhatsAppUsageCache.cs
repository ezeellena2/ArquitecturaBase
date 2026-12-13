using System.Security.Cryptography;
using System.Text;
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

internal sealed class WhatsAppUsageCache(RedisCache cache, IWhatsAppPricingAnalyticsClient analytics,
    IOptions<WhatsAppOptions> options, IOptions<LoginCodeHashOptions> hashing, ILogger<WhatsAppUsageCache> logger) : IWhatsAppUsageCache
{
    private static readonly TimeSpan CurrentMonthExpiration = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ClosedMonthExpiration = TimeSpan.FromHours(6);
    private static long lastWarning;

    public bool IsConfigured => analytics.IsConfigured;

    public async Task<Result<WhatsAppPricingAnalytics>> ReadAsync(WhatsAppUsageRead request, CancellationToken cancellationToken)
    {
        var attempt = new ReadAttempt(request);
        try
        {
            var result = await cache.GetOrCreateInOwnScopeAsync<IWhatsAppPricingAnalyticsClient, ReadAttempt, WhatsAppPricingAnalytics?>(
                KeyOf(request), attempt, static (provider, state, token) => state.ReadAsync(provider, token),
                request.IsCurrent ? CurrentMonthExpiration : ClosedMonthExpiration, keep: static value => value is not null, cancellationToken);
            return attempt.Response ?? (result is null ? Result.Failure<WhatsAppPricingAnalytics>(WhatsAppUsageErrors.Unavailable) : Result.Success(result));
        }
        catch (RedisCache.FillWaitTimeoutException)
        {
            // M12: Redis answered. Another read from Meta was in progress, or this one, which the wait cut: Meta is not called again.
            return attempt.Response ?? Result.Failure<WhatsAppPricingAnalytics>(WhatsAppUsageErrors.Unavailable);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            cancellationToken.ThrowIfCancellationRequested();
            WhatsAppCacheLog.Fallback(logger, ref lastWarning, "usage", exception);
            // If publication fails after Meta replied, the reply still serves this request.
            if (attempt.Response is { } completed) return completed;
            if (attempt.Started) return WhatsAppUsageErrors.Unavailable;
            return await analytics.ReadAsync(request.PhoneNumber, request.StartUtc, request.EndUtc, cancellationToken);
        }
    }

    private RedisCacheKey KeyOf(WhatsAppUsageRead request)
    {
        var secret = Convert.FromBase64String(hashing.Value.HashKey);
        try
        {
            var usageKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, info: "whatsapp-usage-key-v1"u8.ToArray());
            try
            {
                var phone = Convert.ToHexStringLower(HMACSHA256.HashData(usageKey, Encoding.UTF8.GetBytes(request.PhoneNumber)));
                var zone = Uri.EscapeDataString(request.ZoneId);
                // A request near midnight can publish after month close. The closed month always gets a complete read.
                var period = request.IsCurrent ? "open" : "closed";
                return new RedisCacheKey($"whatsapp:usage:{options.Value.WabaId}:{phone}:{request.Month}:{zone}:{period}:v1");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(usageKey);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    private sealed class ReadAttempt(WhatsAppUsageRead request)
    {
        public bool Started { get; private set; }
        public Result<WhatsAppPricingAnalytics>? Response { get; private set; }

        public async Task<WhatsAppPricingAnalytics?> ReadAsync(IWhatsAppPricingAnalyticsClient provider, CancellationToken cancellationToken)
        {
            Started = true;
            var result = await provider.ReadAsync(request.PhoneNumber, request.StartUtc, request.EndUtc, cancellationToken);
            Response = result;
            return result.IsSuccess ? result.Value : null;
        }
    }
}
