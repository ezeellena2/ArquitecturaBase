using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

public sealed class HelpdeskVideoUploadServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task It_issues_a_one_hour_grant_under_the_person_key_and_redacts_the_sas_url_in_to_string()
    {
        var now = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        var userId = Guid.Parse("0193a0c0-1111-7000-8000-000000000001");
        var issuer = new FakeGrantIssuer(available: true);
        var service = new HelpdeskVideoUploadService(
            new FakeCurrentUser { UserId = userId },
            issuer,
            clock,
            NullLogger<HelpdeskVideoUploadService>.Instance);

        var result = await service.CreateAsync(Ct);

        Assert.True(result.IsSuccess);
        Assert.StartsWith($"helpdesk/videos/{userId:D}/", result.Value.Key, StringComparison.Ordinal);
        var suffix = result.Value.Key[($"helpdesk/videos/{userId:D}/".Length)..];
        Assert.True(Guid.TryParseExact(suffix, "D", out var videoId) && videoId != Guid.Empty);
        Assert.Equal(now.UtcDateTime.AddHours(1), result.Value.ExpiresAtUtc);
        Assert.Equal((result.Value.Key, result.Value.ExpiresAtUtc), issuer.LastIssued);
        Assert.Equal($"https://storage.example.test/files-content/{result.Value.Key}?sig=secret-sas-token", result.Value.UploadUrl);
        Assert.DoesNotContain("secret-sas-token", result.Value.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("https://storage.example.test", result.Value.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_private_storage_it_answers_conflict_without_issuing_a_grant()
    {
        var issuer = new FakeGrantIssuer(available: false);
        var service = new HelpdeskVideoUploadService(
            new FakeCurrentUser { UserId = Guid.CreateVersion7() },
            issuer,
            new FakeTimeProvider(),
            NullLogger<HelpdeskVideoUploadService>.Instance);

        var result = await service.CreateAsync(Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(HelpdeskRequestErrors.VideoStorageUnavailable, result.Error);
        Assert.Null(issuer.LastIssued);
    }

    private sealed class FakeGrantIssuer(bool available) : IPrivateFileUploadGrantIssuer
    {
        public bool IsAvailable => available;

        public string? UploadOrigin => available ? "https://storage.example.test" : null;

        public (string Key, DateTime ExpiresAtUtc)? LastIssued { get; private set; }

        public Task<Uri> CreateUploadGrantAsync(string key, DateTime expiresAtUtc, CancellationToken cancellationToken)
        {
            LastIssued = (key, expiresAtUtc);
            return Task.FromResult(new Uri($"https://storage.example.test/files-content/{key}?sig=secret-sas-token"));
        }
    }
}
