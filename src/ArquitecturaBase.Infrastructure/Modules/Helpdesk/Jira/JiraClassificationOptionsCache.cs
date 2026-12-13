using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Jira;

internal sealed partial class JiraClassificationOptionsCache(RedisCache cache, IServiceScopeFactory scopes,
    IOptions<LoginCodeHashOptions> hashing, ILogger<JiraClassificationOptionsCache> logger)
{
    private static readonly TimeSpan Expiration = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan WarningWindow = TimeSpan.FromMinutes(1);
    private readonly byte[] identifierKey = DeriveIdentifierKey(hashing.Value.HashKey);
    private long lastWarning;

    public async Task<HelpdeskClassificationOptionsResult> ListAsync(Uri site, string? project, string issueType, string? account,
        HelpdeskRequestType requestType, CancellationToken cancellationToken)
    {
        var fingerprint = Convert.ToHexStringLower(HMACSHA256.HashData(identifierKey, Encoding.UTF8.GetBytes(
            $"{site.AbsoluteUri}\n{project}\n{issueType}\n{account}")));
        var key = new RedisCacheKey($"jira:classification:{fingerprint}:v1");
        var attempt = new ClassificationLookup(requestType);
        try
        {
            var options = await cache.GetOrCreateInOwnScopeAsync<JiraHelpdeskTicketClient, ClassificationLookup, HelpdeskClassificationOptions?>(
                key, attempt, static (client, lookup, token) => lookup.LoadAsync(client, token),
                Expiration, static value => value is not null, cancellationToken);
            return options is not null ? new HelpdeskClassificationOptionsResult.Listed(options) : attempt.Outcome!;
        }
        catch (RedisCache.FillWaitTimeoutException)
        {
            // M12: Redis answered. Another read of Jira was in progress, or this one, which the wait cut: Jira is not called again.
            return attempt.Outcome ?? new HelpdeskClassificationOptionsResult.Unavailable();
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var previous = Interlocked.Read(ref lastWarning);
            var now = Stopwatch.GetTimestamp();
            if ((previous == 0 || Stopwatch.GetElapsedTime(previous, now) >= WarningWindow)
                && Interlocked.CompareExchange(ref lastWarning, now, previous) == previous)
                LogFallback(logger, exception);
            if (attempt.Outcome is { } outcome) return outcome;

            await using var scope = scopes.CreateAsyncScope();
            var client = scope.ServiceProvider.GetRequiredService<JiraHelpdeskTicketClient>();
            return await client.LoadClassificationOptionsAsync(requestType, cancellationToken);
        }
    }

    private static byte[] DeriveIdentifierKey(string settingsKey)
    {
        var secret = Convert.FromBase64String(settingsKey);
        try
        {
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, info: "helpdesk-jira-classification-key-v1"u8.ToArray());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis did not respond while reading helpdesk classification options from Jira.")]
    private static partial void LogFallback(ILogger logger, Exception exception);

    private sealed class ClassificationLookup(HelpdeskRequestType requestType)
    {
        public HelpdeskClassificationOptionsResult? Outcome { get; private set; }

        public async Task<HelpdeskClassificationOptions?> LoadAsync(JiraHelpdeskTicketClient client, CancellationToken cancellationToken)
        {
            Outcome = await client.LoadClassificationOptionsAsync(requestType, cancellationToken);
            return (Outcome as HelpdeskClassificationOptionsResult.Listed)?.Options;
        }
    }
}
