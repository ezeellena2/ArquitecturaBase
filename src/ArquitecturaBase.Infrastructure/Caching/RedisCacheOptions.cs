using System.ComponentModel.DataAnnotations;

namespace ArquitecturaBase.Infrastructure.Caching;

internal sealed class RedisCacheOptions
{
    public const string SectionName = "Caching";
    internal const int MaximumPayloadBytesLimit = 262_144;

    public string KeyPrefix { get; set; } = string.Empty;

    [Range(1, MaximumPayloadBytesLimit)]
    public int MaximumPayloadBytes { get; set; } = 65_536;

    [Range(1, 60)]
    public int LeaseSeconds { get; set; } = 15;

    [Range(1, 120)]
    public int WaitSeconds { get; set; } = 30;

    [Range(1, 1_000)]
    public int RetryMilliseconds { get; set; } = 25;
}
