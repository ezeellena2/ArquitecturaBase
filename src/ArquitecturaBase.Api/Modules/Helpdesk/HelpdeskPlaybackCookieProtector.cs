using System.Security.Cryptography;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using Microsoft.AspNetCore.DataProtection;

namespace ArquitecturaBase.Api.Modules.Helpdesk;

public sealed class HelpdeskPlaybackCookieProtector(IDataProtectionProvider protection, TimeProvider timeProvider) : IHelpdeskPlaybackToken
{
    internal const string CookieName = "helpdesk-playback";
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly IDataProtector protector = protection.CreateProtector("Helpdesk.VideoPlayback.v1");

    public string Issue(Guid actorUserId, Guid requestId, Guid fileId) =>
        protector.Protect(JsonSerializer.Serialize(new PlaybackGrant(actorUserId, requestId, fileId, timeProvider.GetUtcNow() + Lifetime)));

    public Guid? ReadActor(string cookie, Guid requestId, Guid fileId)
    {
        try
        {
            var grant = JsonSerializer.Deserialize<PlaybackGrant>(protector.Unprotect(cookie));
            return grant is not null && grant.RequestId == requestId && grant.FileId == fileId
                && grant.ExpiresAtUtc > timeProvider.GetUtcNow() ? grant.ActorUserId : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record PlaybackGrant(Guid ActorUserId, Guid RequestId, Guid FileId, DateTimeOffset ExpiresAtUtc);
}
