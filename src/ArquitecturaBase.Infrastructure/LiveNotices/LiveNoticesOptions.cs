using System.ComponentModel.DataAnnotations;

namespace ArquitecturaBase.Infrastructure.LiveNotices;

public sealed class LiveNoticesOptions
{
    public const string SectionName = "LiveNotices";

    [Range(1, 50)]
    public int MaxConnectionsPerUser { get; set; } = 5;

    [Range(1, 5000)]
    public int MaxConnectionsTotal { get; set; } = 200;

    [Range(5, 120)]
    public int HeartbeatSeconds { get; set; } = 25;

    [Range(500, 60000)]
    public int ReconnectRetryMilliseconds { get; set; } = 3000;

    [Range(8, 1024)]
    public int ChannelCapacity { get; set; } = 64;

    [Range(1, 60)]
    public int LimitExceededRetryAfterSeconds { get; set; } = 5;

    /// <summary>M14: cuántos avisos recuerda el hub para que una pestaña que se reconecta se ponga al día sin resincronizar.</summary>
    [Range(0, 100_000)]
    public int ReplayBufferSize { get; set; } = 1024;
}
