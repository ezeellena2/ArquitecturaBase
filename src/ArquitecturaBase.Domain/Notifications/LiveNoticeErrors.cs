using ArquitecturaBase.Domain.Authentication;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Notifications;

public static class LiveNoticeErrors
{
    public const string ConnectionLimitExceededCode = "LiveNotices.Connection.LimitExceeded";

    public static Error TooManyConnections(int retryAfterSeconds = 5) =>
        Error.TooManyRequests(
            ConnectionLimitExceededCode,
            "Too many live notice connections are open.",
            new Dictionary<string, object?> { [LoginCodeErrors.RetryAfterKey] = Math.Max(1, retryAfterSeconds) });
}
