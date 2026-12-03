using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Assistant;

public static class SupportRequestChannelErrors
{
    public const string NotInstalledCode = "Assistant.SupportRequest.NotInstalled";
    public const string ForbiddenCode = "Assistant.SupportRequest.Forbidden";
    public const string InvalidCode = "Assistant.SupportRequest.Invalid";
    public const string RateLimitedCode = "Assistant.SupportRequest.RateLimited";
    public const string AlreadyCreatedCode = "Assistant.SupportRequest.AlreadyCreated";

    public const string LimitPerHourKey = "limitPerHour";
    public const string RetryAfterKey = "retryAfter";
    public const string RequestIdKey = "requestId";
    public const string TicketKeyKey = "ticketKey";

    public static readonly Error NotInstalled =
        Error.Conflict(NotInstalledCode, "Support requests are not installed or enabled.");

    public static readonly Error Forbidden =
        Error.Forbidden(ForbiddenCode, "The account cannot create a support request.");

    public static readonly Error Invalid =
        Error.Validation(InvalidCode, "The support request data is invalid.");

    public static Error RateLimited(int limitPerHour, int retryAfterSeconds)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limitPerHour, 1);
        var waitSeconds = Math.Max(1, retryAfterSeconds);
        return Error.TooManyRequests(
            RateLimitedCode,
            "Too many support requests were created in the last hour.",
            new Dictionary<string, object?>
            {
                [LimitPerHourKey] = limitPerHour,
                [RetryAfterKey] = waitSeconds,
            });
    }

    public static Error AlreadyCreated(Guid requestId, string? ticketKey)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(requestId, Guid.Empty);
        return Error.Conflict(
            AlreadyCreatedCode,
            "This proposal already created a support request.",
            new Dictionary<string, object?>
            {
                [RequestIdKey] = requestId,
                [TicketKeyKey] = ticketKey,
            });
    }

    public static bool TryGetRateLimit(Error error, out int limitPerHour, out int retryAfterSeconds)
    {
        ArgumentNullException.ThrowIfNull(error);
        if (error.Code == RateLimitedCode
            && error.Metadata is { } metadata
            && metadata.TryGetValue(LimitPerHourKey, out var rawLimit) && rawLimit is int limit
            && metadata.TryGetValue(RetryAfterKey, out var rawRetry) && rawRetry is int retry)
        {
            limitPerHour = limit;
            retryAfterSeconds = retry;
            return true;
        }

        limitPerHour = 0;
        retryAfterSeconds = 0;
        return false;
    }

    public static bool TryGetAlreadyCreated(Error error, out Guid requestId, out string? ticketKey)
    {
        ArgumentNullException.ThrowIfNull(error);
        if (error.Code == AlreadyCreatedCode
            && error.Metadata is { } metadata
            && metadata.TryGetValue(RequestIdKey, out var rawId) && rawId is Guid existingId)
        {
            requestId = existingId;
            ticketKey = metadata.TryGetValue(TicketKeyKey, out var rawKey) ? rawKey as string : null;
            return true;
        }

        requestId = Guid.Empty;
        ticketKey = null;
        return false;
    }
}
