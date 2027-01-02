using System.IO.Compression;
using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.ExternalData;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Persistence;
using ArquitecturaBase.Domain.ExternalData;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Caching;

/// <summary>
/// What the modules read, in Redis for five minutes, compressed and sealed with the key ring of the module because it can name people. The
/// key has the connection with its revision, so what was kept stops being used as soon as an administrator pauses, tests or saves it.
/// Without Redis every request reads the other database, as before.
/// </summary>
internal sealed partial class ExternalDataCache(RedisCache cache, ExternalDatabasesKeyRing ring, IExternalDatabaseReader connections, IServiceScopeFactory scopes,
    TimeProvider clock, ILogger<ExternalDataCache> logger) : IExternalDataCache
{
    private static readonly TimeSpan Expiration = TimeSpan.FromMinutes(5);

    public async Task<Result<ExternalDataSnapshot<T>>> ReadAsync<TReader, TState, T>(string connection, string name, TState state,
        Func<TReader, TState, CancellationToken, Task<Result<T>>> read, bool refresh, CancellationToken cancellationToken)
        where TReader : notnull
    {
        ArgumentNullException.ThrowIfNull(read);
        var attempt = new Attempt<TReader, TState, T>(state, read, clock);
        // One that is not ready, or whose proof has to be renewed, is for the read to solve. Renewing it changes its revision.
        if (await connections.FindByCodeAsync(connection, cancellationToken) is not { } saved
            || !ExternalDatabaseConnection.IsReadable(saved.IsEnabled, saved.LastTestStatus, saved.LastTestedAtUtc, clock.GetUtcNow().UtcDateTime))
        {
            return await ReadDirectlyAsync(attempt, cancellationToken);
        }

        var key = new RedisCacheKey($"external-data:{saved.Id:N}:{saved.Revision}:{name}");
        try
        {
            if (refresh)
            {
                await cache.RemoveAsync(key, cancellationToken);
            }

            var kept = await cache.GetOrCreateInOwnScopeAsync<TReader, (Attempt<TReader, TState, T> Attempt, ExternalDatabasesKeyRing Ring, string Key), ExternalDataEnvelope?>(
                key, (attempt, ring, key.Value),
                static async (reader, fill, ct) => (await fill.Attempt.ReadAsync(reader, ct)) is { IsSuccess: true } answer ? fill.Ring.Seal(fill.Key, Pack(answer.Value)) : null,
                Expiration, static envelope => envelope is not null, cancellationToken, RedisCacheOptions.MaximumPayloadBytesLimit);
            if (attempt.Answer is null && kept is not null && ring.Unseal(key.Value, kept) is { } packed && Unpack<T>(packed) is { } snapshot)
            {
                return snapshot;
            }
        }
        catch (RedisCache.FillWaitTimeoutException)
        {
            // M12: this read or another one was in progress and took too long. The other database is not asked again.
            return attempt.Answer ?? ExternalDataErrors.Unavailable;
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            cancellationToken.ThrowIfCancellationRequested();
            LogRedisUnavailable(exception);
            if (attempt is { Started: true, Answer: null })
            {
                return ExternalDataErrors.Unavailable;
            }
        }

        return attempt.Answer ?? await ReadDirectlyAsync(attempt, cancellationToken);
    }

    private async Task<Result<ExternalDataSnapshot<T>>> ReadDirectlyAsync<TReader, TState, T>(Attempt<TReader, TState, T> attempt, CancellationToken cancellationToken)
        where TReader : notnull
    {
        await using var scope = scopes.CreateAsyncScope();
        return await attempt.ReadAsync(scope.ServiceProvider.GetRequiredService<TReader>(), cancellationToken);
    }

    private static byte[] Pack<T>(ExternalDataSnapshot<T> snapshot)
    {
        using var packed = new MemoryStream();
        using (var compressed = new BrotliStream(packed, CompressionLevel.Fastest))
        {
            JsonSerializer.Serialize(compressed, snapshot);
        }

        return packed.ToArray();
    }

    private static ExternalDataSnapshot<T>? Unpack<T>(byte[] packed)
    {
        try
        {
            using var compressed = new BrotliStream(new MemoryStream(packed), CompressionMode.Decompress);
            return JsonSerializer.Deserialize<ExternalDataSnapshot<T>>(compressed);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis did not respond while reading another database. The answer comes directly from it.")]
    private partial void LogRedisUnavailable(Exception exception);

    /// <summary>The read of this request. Its answer outlives a failure of Redis, so the other database is not asked twice.</summary>
    private sealed class Attempt<TReader, TState, T>(TState state, Func<TReader, TState, CancellationToken, Task<Result<T>>> read, TimeProvider clock)
    {
        public bool Started { get; private set; }
        public Result<ExternalDataSnapshot<T>>? Answer { get; private set; }

        public async Task<Result<ExternalDataSnapshot<T>>> ReadAsync(TReader reader, CancellationToken cancellationToken)
        {
            Started = true;
            var content = await read(reader, state, cancellationToken);
            return Answer = content.IsSuccess ? new ExternalDataSnapshot<T>(content.Value, clock.GetUtcNow().UtcDateTime) : content.Error;
        }
    }
}
