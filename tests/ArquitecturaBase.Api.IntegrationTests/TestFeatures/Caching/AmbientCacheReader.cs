using System.Globalization;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Caching;

internal sealed class AmbientCacheReader(ICurrentUser user, IRequestInfo request)
{
    public CacheAmbientState Read() => new(CultureInfo.CurrentCulture.Name, CultureInfo.CurrentUICulture.Name,
        user.UserId, user.IsAuthenticated, user.SessionExpiresAtUtc, request.IpAddress, request.UserAgent);
}

internal sealed record CacheAmbientState(string Culture, string UiCulture, Guid? UserId, bool IsAuthenticated,
    DateTimeOffset? SessionExpiresAtUtc, string? IpAddress, string? UserAgent);
